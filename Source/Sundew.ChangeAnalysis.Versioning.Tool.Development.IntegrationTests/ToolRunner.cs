// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolRunner.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

/// <summary>
/// Runs the tool that was built, as a process of its own.
/// </summary>
internal static class ToolRunner
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="globalPackagesFolder">The global packages folder that the tool looks for dependencies in, so that what the machine has restored plays no part.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The exit code and the output.</returns>
    public static async Task<ToolResult> RunAsync(string globalPackagesFolder, params string[] arguments)
    {
        var toolPath = Path.GetFullPath(typeof(ToolRunner).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "ToolPath").Value!);
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.Environment["NUGET_PACKAGES"] = globalPackagesFolder;
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add(toolPath);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        return new ToolResult(process.ExitCode, output, await error.ConfigureAwait(false));
    }
}
