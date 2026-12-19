// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BaseRestore.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

/// <summary>
/// Restores projects of the copy of the base of the changes, so that they can be compiled as the projects are, see <c>--base sources</c> of a prediction.
/// The projects are restored together, through a solution of their own that is written into the copy, in the directory that the projects are given in,
/// so that the restore reads the NuGet.Config files of the copy, and those above the repository, which <see cref="BaseTree"/> copies above the copy, as a restore of the projects in the repository reads those of the repository.
/// A project that they reference is restored with them. The audit of the packages is turned off, since a release of the past may well use a package that has a known vulnerability by now.
/// </summary>
internal static class BaseRestore
{
    private const int MaximumOutputLines = 10;
    private const string CSharpProjectType = "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}";
    private const string VisualBasicProjectType = "{F184B08F-C81C-45F6-A57F-5ABD9991F28F}";
    private const string FSharpProjectType = "{F2A71F9B-5D33-465A-A702-920D77279786}";
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Restores the projects.
    /// </summary>
    /// <param name="sdk">The SDK that restores them, the one that the projects are built with.</param>
    /// <param name="directory">The directory of the copy that the solution is written into.</param>
    /// <param name="projectFilePaths">The full paths of the projects in the copy.</param>
    /// <param name="description">How the base is described in a message, such as the name of its tag and its commit.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The path of the solution that was restored, or why the restore failed, with what it wrote, in short.</returns>
    public static async Task<R<string, string>> RestoreAsync(SdkInfo sdk, string directory, IReadOnlyList<string> projectFilePaths, string description, CancellationToken cancellationToken)
    {
        var solutionPath = Path.Combine(directory, $"sva-base-restore-{Guid.NewGuid():N}.sln");
        try
        {
            await File.WriteAllTextAsync(solutionPath, CreateSolution(directory, projectFilePaths), Utf8, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return R.Error($"The projects at {description} could not be restored, so their public API cannot be compiled: '{solutionPath}' could not be written: {exception.Message}");
        }

        var startInfo = new ProcessStartInfo(sdk.Dotnet)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        BuildHostProcess.PrepareEnvironment(startInfo);
        foreach (var argument in new[] { "restore", solutionPath, "--disable-build-servers", "-nologo", "-verbosity:quiet", "-property:Configuration=Release", "-property:NuGetAudit=false" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            return R.Error($"The projects at {description} could not be restored, so their public API cannot be compiled: '{sdk.Dotnet}' could not be started: {exception.Message}");
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(Timeout);
        try
        {
            process.StandardInput.Close();
            var outputTask = process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeoutSource.Token);
            await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                return R.Error($"The projects at {description} could not be restored (exit code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}), so their public API cannot be compiled: {Summarize(await outputTask.ConfigureAwait(false) + Environment.NewLine + await errorTask.ConfigureAwait(false))}");
            }

            return R.Success(solutionPath);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process);
            return R.Error($"The projects at {description} were not restored within {Timeout.TotalMinutes.ToString("0", CultureInfo.InvariantCulture)} minutes, so their public API cannot be compiled.");
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    /// <summary>
    /// Writes a solution of the projects, each with a name of its own, and with the configurations that a restore of the Release configuration looks for.
    /// </summary>
    /// <param name="directory">The directory of the solution.</param>
    /// <param name="projectFilePaths">The full paths of the projects.</param>
    /// <returns>The text of the solution.</returns>
    private static string CreateSolution(string directory, IReadOnlyList<string> projectFilePaths)
    {
        var projects = projectFilePaths.Distinct(StringComparer.OrdinalIgnoreCase).Select(x => (Path: x, Id: Guid.NewGuid().ToString("B").ToUpperInvariant())).ToList();
        var builder = new StringBuilder();
        builder.Append("Microsoft Visual Studio Solution File, Format Version 12.00\r\n");

        // A solution refuses two projects of the same name (MSB5004), which projects in different folders may well have, such as two Shop.csproj, so a name that is taken is given a number.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, id) in projects)
        {
            var fileName = Path.GetFileNameWithoutExtension(path);
            var name = fileName;
            for (var number = 2; !names.Add(name); number++)
            {
                name = $"{fileName}.{number.ToString(CultureInfo.InvariantCulture)}";
            }

            var type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".vbproj" => VisualBasicProjectType,
                ".fsproj" => FSharpProjectType,
                _ => CSharpProjectType,
            };
            builder.Append(CultureInfo.InvariantCulture, $"Project(\"{type}\") = \"{name}\", \"{Path.GetRelativePath(directory, path)}\", \"{id}\"\r\nEndProject\r\n");
        }

        builder.Append("Global\r\n\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n\t\tDebug|Any CPU = Debug|Any CPU\r\n\t\tRelease|Any CPU = Release|Any CPU\r\n\tEndGlobalSection\r\n");
        builder.Append("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n");
        foreach (var (_, id) in projects)
        {
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                builder.Append(CultureInfo.InvariantCulture, $"\t\t{id}.{configuration}|Any CPU.ActiveCfg = {configuration}|Any CPU\r\n\t\t{id}.{configuration}|Any CPU.Build.0 = {configuration}|Any CPU\r\n");
            }
        }

        builder.Append("\tEndGlobalSection\r\nEndGlobal\r\n");
        return builder.ToString();
    }

    /// <summary>
    /// Gives the errors that a restore wrote, or its last lines when it wrote none, without the lines that MSBuild repeats in its summary.
    /// </summary>
    /// <param name="output">What the restore wrote.</param>
    /// <returns>The summary.</returns>
    private static string Summarize(string output)
    {
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        var errors = lines.Where(x => x.Contains(": error ", StringComparison.OrdinalIgnoreCase)).ToList();
        var shown = errors.Count > 0 ? errors : lines.TakeLast(MaximumOutputLines).ToList();
        var text = string.Join(Environment.NewLine, shown.Take(MaximumOutputLines));
        return shown.Count > MaximumOutputLines ? $"{text}{Environment.NewLine}and {shown.Count - MaximumOutputLines} more" : text.Length == 0 ? "it wrote nothing." : text;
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
