// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PhysicalPath.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Gives paths without the symbolic links and junctions in their directories, so that paths that reach the same file through different directories compare equal.
/// Git names files by the directories they physically are in, while a path that a user gives, or that a build wrote, can go through a link,
/// such as a checkout in <c>/tmp</c> on macOS, which is <c>/private/tmp</c>.
/// </summary>
public sealed class PhysicalPath
{
    private const int MaximumLinks = 40;
    private readonly Dictionary<string, string> directories = new(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// Gets the full path of a directory, with every directory in it that is a link replaced by the directory it links to.
    /// A part of the path that does not exist, or that cannot be read, is kept as it is.
    /// </summary>
    /// <param name="path">The path of the directory.</param>
    /// <returns>The physical path.</returns>
    public static string ResolveDirectory(string path)
    {
        return new PhysicalPath().GetDirectory(path);
    }

    /// <summary>
    /// Gets the full path of a file whose directory is resolved, see <see cref="ResolveDirectory"/>.
    /// The file itself is kept as it is, also when it is a link, because that is how both git and a compiler name it.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The physical path.</returns>
    public string GetFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        return directory == null ? fullPath : Path.Combine(this.GetDirectory(directory), Path.GetFileName(fullPath));
    }

    /// <summary>
    /// Gets the full path of a directory, with every directory in it that is a link replaced by the directory it links to, see <see cref="ResolveDirectory"/>.
    /// The directories that were resolved are remembered.
    /// </summary>
    /// <param name="path">The path of the directory.</param>
    /// <returns>The physical path.</returns>
    public string GetDirectory(string path)
    {
        return this.GetDirectory(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), 0);
    }

    private string GetDirectory(string fullPath, int links)
    {
        if (this.directories.TryGetValue(fullPath, out var known))
        {
            return known;
        }

        var parent = Path.GetDirectoryName(fullPath);
        var resolved = parent == null ? fullPath : Path.Combine(this.GetDirectory(parent, links), Path.GetFileName(fullPath));
        try
        {
            // A link can point to another link, or into a directory that goes through one, so its target is resolved as well.
            var directory = new DirectoryInfo(resolved);
            if (links < MaximumLinks && directory.Exists && directory.LinkTarget != null && directory.ResolveLinkTarget(true) is { } target)
            {
                resolved = this.GetDirectory(Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.FullName)), links + 1);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A directory that cannot be read is taken as it is.
        }

        this.directories[fullPath] = resolved;
        return resolved;
    }
}
