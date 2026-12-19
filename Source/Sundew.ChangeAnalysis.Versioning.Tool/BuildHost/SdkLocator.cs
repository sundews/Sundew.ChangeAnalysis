// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SdkLocator.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Finds the .NET SDK that a directory chooses, as <c>dotnet --version</c> run in it tells, which the global.json files above it decide.
/// </summary>
internal static class SdkLocator
{
    /// <summary>
    /// The oldest runtime that the MSBuild of an SDK may run on for the build host, which targets it.
    /// </summary>
    public const int MinimumRuntimeMajor = 8;

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Finds the SDK of a directory.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The SDK, or why it was not found.</returns>
    public static async Task<R<SdkInfo, ProjectError>> ResolveAsync(string directory, CancellationToken cancellationToken)
    {
        var dotnet = DotnetExecutable.Find();
        var versionResult = await RunAsync(dotnet, directory, "--version", cancellationToken).ConfigureAwait(false);
        if (!versionResult.TryGet(out var versionOutput, out var versionError))
        {
            return R.Error(versionError);
        }

        var version = versionOutput.Trim();
        var root = DotnetExecutable.GetRootDirectory(dotnet);
        var sdkDirectory = root == null ? null : Path.Combine(root, "sdk", version);
        if (sdkDirectory == null || !Directory.Exists(sdkDirectory))
        {
            // The SDK may be installed elsewhere than next to the executable, which the list of the SDKs tells.
            var listResult = await RunAsync(dotnet, directory, "--list-sdks", cancellationToken).ConfigureAwait(false);
            if (!listResult.TryGet(out var list, out var listError))
            {
                return R.Error(listError);
            }

            sdkDirectory = list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => x.StartsWith(version + " [", StringComparison.Ordinal) && x.EndsWith(']'))
                .Select(x => Path.Combine(x[(version.Length + 2)..^1], version))
                .FirstOrDefault(Directory.Exists);
            if (sdkDirectory == null)
            {
                return R.Error(ProjectError._SdkNotFound(directory, $"dotnet --version gives {version}, whose folder is not found among the SDKs: {list}"));
            }
        }

        var runtimeMajor = GetRuntimeMajor(sdkDirectory);
        if (runtimeMajor == null)
        {
            return R.Error(ProjectError._SdkNotFound(directory, $"'{Path.Combine(sdkDirectory, "MSBuild.runtimeconfig.json")}' could not be read, so the runtime that its MSBuild needs is not known."));
        }

        if (runtimeMajor < MinimumRuntimeMajor)
        {
            return R.Error(ProjectError._SdkNotSupported(directory, version, $"its MSBuild runs on .NET {runtimeMajor}, and the prediction needs an SDK of .NET {MinimumRuntimeMajor} or later"));
        }

        var (compilerVersion, compilerProductVersion) = GetCompilerVersion(sdkDirectory);
        return R.Success(new SdkInfo(dotnet, sdkDirectory, version, runtimeMajor.Value, compilerVersion, compilerProductVersion));
    }

    private static int? GetRuntimeMajor(string sdkDirectory)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(sdkDirectory, "MSBuild.runtimeconfig.json")));
            var options = document.RootElement.GetProperty("runtimeOptions");
            var framework = options.TryGetProperty("framework", out var single) ? single : options.GetProperty("frameworks")[0];
            return Version.TryParse(framework.GetProperty("version").GetString()?.Split('-')[0], out var version) ? version.Major : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static (Version? Version, string? ProductVersion) GetCompilerVersion(string sdkDirectory)
    {
        var path = Path.Combine(sdkDirectory, "Roslyn", "bincore", "Microsoft.CodeAnalysis.dll");
        try
        {
            return File.Exists(path) ? (AssemblyName.GetAssemblyName(path).Version, FileVersionInfo.GetVersionInfo(path).ProductVersion) : (null, null);
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static async Task<R<string, ProjectError>> RunAsync(string dotnet, string directory, string argument, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        BuildHostProcess.PrepareEnvironment(startInfo);
        startInfo.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return R.Error(ProjectError._DotnetNotFound(dotnet));
        }

        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode == 0
            ? R.Success(await output.ConfigureAwait(false))
            : R.Error(ProjectError._SdkNotFound(directory, $"dotnet {argument} failed with the exit code {process.ExitCode}: {await output.ConfigureAwait(false)}{await error.ConfigureAwait(false)}"));
    }
}
