// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DotnetCommand.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

/// <summary>
/// Runs dotnet in a repository of a test, as a pipeline would before the tool: restore, and pack for the release.
/// </summary>
internal static class DotnetCommand
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Runs dotnet with a global packages folder of its own, without a build server or nodes that stay.
    /// </summary>
    /// <param name="workingDirectory">The directory that dotnet runs in, whose global.json and NuGet.Config files it reads.</param>
    /// <param name="globalPackagesFolder">The global packages folder.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The exit code and the output.</returns>
    public static async Task<ToolResult> RunAsync(string workingDirectory, string globalPackagesFolder, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // What dotnet run of the tests sets for the MSBuild of its SDK would make dotnet use that SDK instead of the one that global.json chooses.
        foreach (var variable in new[] { "MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildLoadMicrosoftTargetsReadOnly", "DOTNET_HOST_PATH" })
        {
            startInfo.Environment.Remove(variable);
        }

        startInfo.Environment["NUGET_PACKAGES"] = globalPackagesFolder;
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add("--disable-build-servers");
        startInfo.ArgumentList.Add("-p:NuGetAudit=false");
        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        return new ToolResult(process.ExitCode, output, await error.ConfigureAwait(false));
    }
}
