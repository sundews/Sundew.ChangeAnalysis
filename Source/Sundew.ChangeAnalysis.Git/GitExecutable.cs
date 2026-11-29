// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitExecutable.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using System;
using System.IO;

/// <summary>
/// Finds the git executable.
/// </summary>
internal static class GitExecutable
{
    private const string PathVariable = "PATH";
    private const string WindowsExtension = ".exe";
    private const UnixFileMode Executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>
    /// Finds the full path of the specified executable. A name without a directory is looked for in the directories of the path of the environment, and only there:
    /// started by its name, .NET would also look in the current directory, where a repository or a downloaded folder can have put an executable of that name.
    /// </summary>
    /// <param name="executable">The name or the path of the executable.</param>
    /// <returns>The path of the executable, or <c>null</c> when a name is in none of the directories of the path.</returns>
    public static string? Find(string executable)
    {
        if (executable.Contains(Path.DirectorySeparatorChar) || executable.Contains(Path.AltDirectorySeparatorChar))
        {
            return executable;
        }

        var fileName = OperatingSystem.IsWindows() && !Path.HasExtension(executable) ? executable + WindowsExtension : executable;
        var directories = Environment.GetEnvironmentVariable(PathVariable)?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        foreach (var directory in directories)
        {
            // A relative directory, such as '.', is relative to the current directory.
            var unquotedDirectory = directory.Trim('"');
            if (!Path.IsPathFullyQualified(unquotedDirectory))
            {
                continue;
            }

            var path = Path.Combine(unquotedDirectory, fileName);
            if (File.Exists(path) && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & Executable) != 0))
            {
                return path;
            }
        }

        return null;
    }
}
