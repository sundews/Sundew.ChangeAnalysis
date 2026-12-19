// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildHostProcess.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.BuildHost;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// The build host of sva as a process: it runs the MSBuild of the SDK that the projects choose, on the runtime that this MSBuild was built for, and answers requests with one JSON object on each line.
/// Its nodes and it end when it is disposed.
/// </summary>
internal sealed class BuildHostProcess : IAsyncDisposable
{
    private const int MaximumErrorOutput = 64 * 1024;
    private const int MaximumNodes = 8;
    private const int ShutdownMilliseconds = 5000;
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(2);

    // What a build that runs the tool sets for its own MSBuild, which would make the host load another SDK than the one that global.json chooses.
    private static readonly string[] InheritedMSBuildVariables = ["MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildLoadMicrosoftTargetsReadOnly", "MSBUILDNOINPROCNODE", "DOTNET_HOST_PATH"];

    private readonly Process process;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<Protocol.HostResponse>> pending = new();
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly StringBuilder errorOutput = new();
    private readonly Lock errorLock = new();
    private int nextId;
    private Task? readTask;
    private bool isDisposed;

    private BuildHostProcess(Process process)
    {
        this.process = process;
    }

    /// <summary>
    /// Gets the directory that the host and the file that design-time builds import are in, next to the tool.
    /// </summary>
    public static string HostDirectory => Path.Combine(AppContext.BaseDirectory, "BuildHost");

    /// <summary>
    /// Gets what the host wrote when it was ready.
    /// </summary>
    public Protocol.Ready? Ready { get; private set; }

    /// <summary>
    /// Removes what MSBuild of another build sets from the environment of a process, and keeps MSBuild from leaving nodes or a server running.
    /// </summary>
    /// <param name="startInfo">The start info of the process.</param>
    public static void PrepareEnvironment(ProcessStartInfo startInfo)
    {
        foreach (var variable in InheritedMSBuildVariables)
        {
            startInfo.Environment.Remove(variable);
        }

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
    }

    /// <summary>
    /// Starts the host for an SDK.
    /// </summary>
    /// <param name="sdk">The SDK.</param>
    /// <param name="workingDirectory">The directory of the projects.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The host once it is ready, or why it could not start.</returns>
    public static async Task<R<BuildHostProcess, ProjectError>> StartAsync(SdkInfo sdk, string workingDirectory, CancellationToken cancellationToken)
    {
        var hostPath = Path.Combine(HostDirectory, "Sundew.ChangeAnalysis.BuildHost.dll");
        if (!File.Exists(hostPath))
        {
            return R.Error(ProjectError._BuildHostFailed(null, $"'{hostPath}' does not exist, so the tool is not installed as a whole."));
        }

        var startInfo = new ProcessStartInfo(sdk.Dotnet)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        PrepareEnvironment(startInfo);

        // The host runs on the runtime that the MSBuild of the SDK was built for, as the SDK runs it, which is .NET 8 or later, see SdkLocator.
        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add("--runtimeconfig");
        startInfo.ArgumentList.Add(Path.Combine(sdk.Directory, "MSBuild.runtimeconfig.json"));

        startInfo.ArgumentList.Add(hostPath);
        startInfo.ArgumentList.Add("--msbuild-path");
        startInfo.ArgumentList.Add(sdk.Directory);
        startInfo.ArgumentList.Add("--max-nodes");
        startInfo.ArgumentList.Add(Math.Clamp(Environment.ProcessorCount, 1, MaximumNodes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            process.Dispose();
            return R.Error(ProjectError._BuildHostFailed(null, $"'{sdk.Dotnet}' could not be started: {exception.Message}"));
        }

        var host = new BuildHostProcess(process);
        process.ErrorDataReceived += (_, line) => host.AppendError(line.Data);
        process.BeginErrorReadLine();
        using var readyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readyTimeout.CancelAfter(ReadyTimeout);
        string? readyLine;
        try
        {
            readyLine = await process.StandardOutput.ReadLineAsync(readyTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await host.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return R.Error(ProjectError._BuildHostFailed(null, $"It was not ready within {ReadyTimeout.TotalSeconds:0} seconds. {host.GetErrorOutput()}"));
        }

        Protocol.Ready? ready = null;
        try
        {
            ready = readyLine == null ? null : JsonSerializer.Deserialize(readyLine, Protocol.Context.Default.Ready);
        }
        catch (JsonException)
        {
            // Not the message of the host.
        }

        if (ready == null)
        {
            var exitCode = process.WaitForExit(ShutdownMilliseconds) ? process.ExitCode : (int?)null;
            var output = host.GetErrorOutput();
            await host.DisposeAsync().ConfigureAwait(false);
            return R.Error(ProjectError._BuildHostFailed(exitCode, $"{readyLine} {output}".Trim()));
        }

        host.Ready = ready;
        host.readTask = Task.Run(host.ReadAsync, CancellationToken.None);
        return R.Success(host);
    }

    /// <summary>
    /// Sends a request and waits for its response.
    /// </summary>
    /// <param name="kind">The kind of request, see <see cref="Protocol"/>.</param>
    /// <param name="designTimeBuild">The design-time build, for that kind.</param>
    /// <param name="timeout">How long the response may take.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The response, or why there is none.</returns>
    public async Task<R<Protocol.HostResponse, ProjectError>> SendAsync(string kind, Protocol.DesignTimeBuildRequest? designTimeBuild, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref this.nextId);
        var completion = new TaskCompletionSource<Protocol.HostResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.pending[id] = completion;
        try
        {
            var line = JsonSerializer.Serialize(new Protocol.HostRequest(id, kind, designTimeBuild), Protocol.Context.Default.HostRequest);
            await this.writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await this.process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
                await this.process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                this.writeGate.Release();
            }

            return R.Success(await completion.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false));
        }
        catch (TimeoutException)
        {
            this.Kill();
            return R.Error(ProjectError._BuildHostFailed(null, $"It did not answer within {timeout.TotalSeconds:0} seconds, so it was stopped. {this.GetErrorOutput()}"));
        }
        catch (IOException exception)
        {
            return R.Error(ProjectError._BuildHostFailed(this.GetExitCode(), $"{exception.Message} {this.GetErrorOutput()}"));
        }
        catch (BuildHostEndedException exception)
        {
            return R.Error(ProjectError._BuildHostFailed(exception.ExitCode, this.GetErrorOutput()));
        }
        finally
        {
            this.pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// Ends the host: asks it to shut down, which ends its nodes, and stops it and its children when it does not end in time.
    /// </summary>
    /// <returns>A task.</returns>
    public async ValueTask DisposeAsync()
    {
        if (this.isDisposed)
        {
            return;
        }

        this.isDisposed = true;
        try
        {
            if (!this.process.HasExited)
            {
                var line = JsonSerializer.Serialize(new Protocol.HostRequest(0, Protocol.Shutdown, null), Protocol.Context.Default.HostRequest);
                await this.process.StandardInput.WriteLineAsync(line).ConfigureAwait(false);
                this.process.StandardInput.Close();
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // The host has ended.
        }

        try
        {
            using var shutdown = new CancellationTokenSource(ShutdownMilliseconds);
            await this.process.WaitForExitAsync(shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            this.Kill();
        }

        if (this.readTask != null)
        {
            await this.readTask.ConfigureAwait(false);
        }

        this.process.Dispose();
        this.writeGate.Dispose();
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await this.process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                Protocol.HostResponse? response;
                try
                {
                    response = JsonSerializer.Deserialize(line, Protocol.Context.Default.HostResponse);
                }
                catch (JsonException)
                {
                    this.AppendError(line);
                    continue;
                }

                if (response != null && this.pending.TryGetValue(response.Id, out var completion))
                {
                    completion.TrySetResult(response);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The host ended.
        }

        // Every request that has no response gets none anymore.
        var exitCode = this.GetExitCode();
        foreach (var completion in this.pending.Values)
        {
            completion.TrySetException(new BuildHostEndedException(exitCode));
        }
    }

    private int? GetExitCode()
    {
        try
        {
            return this.process.WaitForExit(ShutdownMilliseconds) ? this.process.ExitCode : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void Kill()
    {
        try
        {
            this.process.Kill(true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The process has ended in the meantime.
        }
    }

    private void AppendError(string? line)
    {
        if (line == null)
        {
            return;
        }

        lock (this.errorLock)
        {
            this.errorOutput.AppendLine(line);
            if (this.errorOutput.Length > MaximumErrorOutput)
            {
                this.errorOutput.Remove(0, this.errorOutput.Length - MaximumErrorOutput);
            }
        }
    }

    private string GetErrorOutput()
    {
        lock (this.errorLock)
        {
            return this.errorOutput.ToString().Trim();
        }
    }

    private sealed class BuildHostEndedException(int? exitCode) : Exception($"The build host ended with the exit code {exitCode}.")
    {
        public int? ExitCode { get; } = exitCode;
    }
}
