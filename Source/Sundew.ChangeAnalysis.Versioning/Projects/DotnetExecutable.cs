// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DotnetExecutable.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.IO;

/// <summary>
/// Finds the dotnet executable that runs the SDKs.
/// </summary>
public static class DotnetExecutable
{
    private const string DotnetName = "dotnet";
    private const string PathVariable = "PATH";

    /// <summary>
    /// Finds the dotnet executable: the one that runs this process, if it is one, and otherwise the one in the directories of the path of the environment.
    /// The tool runs on the dotnet that started it, whose SDKs are the ones that global.json chooses from. A name without a directory is only looked for in the path of the environment,
    /// and never in the current directory, where a repository could have put an executable of that name.
    /// </summary>
    /// <returns>The full path of the executable, or its name when it is not found, which starting it then fails with.</returns>
    public static string Find()
    {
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

    /// <summary>
    /// Gets the directory of the installation of .NET that an executable belongs to, following a symbolic link to it, such as /usr/bin/dotnet.
    /// </summary>
    /// <param name="executable">The full path of the executable.</param>
    /// <returns>The directory, or <c>null</c> when the path is not a full path.</returns>
    public static string? GetRootDirectory(string executable)
    {
        if (!Path.IsPathFullyQualified(executable))
        {
            return null;
        }

        try
        {
            var target = File.ResolveLinkTarget(executable, true);
            return Path.GetDirectoryName(target?.FullName ?? executable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Path.GetDirectoryName(executable);
        }
    }
}
