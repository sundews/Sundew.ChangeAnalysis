// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DotnetProjectEvaluationRunner.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;

/// <summary>
/// Evaluates projects with <c>dotnet msbuild</c> and its <c>-getProperty</c> and <c>-getItem</c> options, which evaluate a project without running a target: nothing is restored, built or written.
/// MSBuild runs in the directory of the project, so that the <c>global.json</c> above it chooses the SDK, and neither a node nor a server of MSBuild is left running.
/// </summary>
public sealed class DotnetProjectEvaluationRunner : IProjectEvaluationRunner
{
    private const string DotnetName = "dotnet";
    private const string PathVariable = "PATH";
    private static readonly UTF8Encoding Utf8 = new(false);

    // What the build that runs the tool, if one does, sets for its own MSBuild, which would make MSBuild load another SDK than the one that global.json chooses.
    private static readonly string[] InheritedMSBuildVariables = ["MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildLoadMicrosoftTargetsReadOnly", "MSBUILDNOINPROCNODE"];

    private readonly string executable;

    /// <summary>
    /// Initializes a new instance of the <see cref="DotnetProjectEvaluationRunner"/> class.
    /// </summary>
    /// <param name="executable">The dotnet executable, or <c>null</c> for the one that runs this process, if it is one, and otherwise the one in the directories of the path of the environment.</param>
    public DotnetProjectEvaluationRunner(string? executable = null)
    {
        this.executable = executable ?? FindDotnet();
    }

    /// <summary>
    /// Gets how long the evaluation of one project may take.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <inheritdoc/>
    public async Task<R<ProjectEvaluationOutput, ProjectError>> RunAsync(ProjectEvaluationRequest request, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(this.executable)
        {
            WorkingDirectory = Path.GetDirectoryName(request.ProjectFilePath)!,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // MSBuild must not leave nodes or a server running, nor ask anything or write more than the result.
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        foreach (var variable in InheritedMSBuildVariables)
        {
            startInfo.Environment.Remove(variable);
        }

        startInfo.ArgumentList.Add("msbuild");
        startInfo.ArgumentList.Add(request.ProjectFilePath);
        startInfo.ArgumentList.Add("-nologo");
        foreach (var property in request.Properties)
        {
            startInfo.ArgumentList.Add("-getProperty:" + property);
        }

        foreach (var item in request.Items)
        {
            startInfo.ArgumentList.Add("-getItem:" + item);
        }

        foreach (var target in request.Targets)
        {
            startInfo.ArgumentList.Add("-target:" + target);
        }

        foreach (var (name, value) in request.GlobalProperties)
        {
            // A semicolon would separate two properties.
            startInfo.ArgumentList.Add($"-property:{name}={value.Replace(";", "%3B", StringComparison.Ordinal)}");
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return R.Error(ProjectError._DotnetNotFound(this.executable));
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(this.Timeout);
        try
        {
            process.StandardInput.Close();
            var outputTask = process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeoutSource.Token);
            await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
            return R.Success(new ProjectEvaluationOutput(process.ExitCode, await outputTask.ConfigureAwait(false), await errorTask.ConfigureAwait(false)));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process);
            return R.Error(ProjectError._EvaluationTimedOut(request.ProjectFilePath, this.Timeout));
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    private static string FindDotnet()
    {
        // The tool runs on the dotnet that started it, whose SDKs are the ones that global.json chooses from. A name without a directory is only looked for in the path of the environment,
        // and never in the current directory, where a repository could have put an executable of that name.
        var fileName = OperatingSystem.IsWindows() ? DotnetName + ".exe" : DotnetName;
        if (Environment.ProcessPath is { } processPath && string.Equals(Path.GetFileName(processPath), fileName, StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        foreach (var directory in Environment.GetEnvironmentVariable(PathVariable)?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
        {
            var unquotedDirectory = directory.Trim('"');
            if (Path.IsPathFullyQualified(unquotedDirectory) && File.Exists(Path.Combine(unquotedDirectory, fileName)))
            {
                return Path.Combine(unquotedDirectory, fileName);
            }
        }

        return fileName;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (InvalidOperationException)
        {
            // The process has ended in the meantime.
        }
    }
}
