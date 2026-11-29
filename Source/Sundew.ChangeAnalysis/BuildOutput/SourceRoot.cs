// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceRoot.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// A directory of source files and the path that a build wrote for it in the debug information of its assemblies.
/// A build that is to give the same assemblies wherever it runs, as the build of a build server does, does not write the paths of the source files as they are:
/// it writes the directory of the repository as <c>/_/</c>. A source root says which directory such a path stands for, so that the source files are found again.
/// </summary>
/// <param name="MappedPath">The path that the build wrote for the directory, such as <c>/_/</c>.</param>
/// <param name="Path">The path of the directory.</param>
public sealed record SourceRoot(string MappedPath, string Path)
{
    /// <summary>
    /// The path that a build writes for the directory of the repository.
    /// </summary>
    public const string RepositoryMappedPath = "/_/";

    /// <summary>
    /// Creates the source root of the specified repository, for a build that wrote <see cref="RepositoryMappedPath"/> for its directory.
    /// </summary>
    /// <param name="repositoryPath">The path of the directory of the repository.</param>
    /// <returns>The source root.</returns>
    public static SourceRoot ForRepository(string repositoryPath)
    {
        return new SourceRoot(RepositoryMappedPath, repositoryPath);
    }

    /// <summary>
    /// Orders the specified source roots so that a path is given the directory of the root that says most about it.
    /// </summary>
    /// <param name="sourceRoots">The source roots.</param>
    /// <returns>The source roots, the one with the longest mapped path first.</returns>
    internal static IReadOnlyList<SourceRoot> Order(IEnumerable<SourceRoot> sourceRoots)
    {
        return sourceRoots.Where(x => x.MappedPath.Length > 0).OrderByDescending(x => x.MappedPath.Length).ToArray();
    }

    /// <summary>
    /// Gets the path of the source file that the specified path of debug information stands for.
    /// </summary>
    /// <param name="path">The path as the debug information has it.</param>
    /// <param name="sourceRoots">The source roots, the one with the longest mapped path first.</param>
    /// <returns>The path in the directory of the source root that the path starts with, or the path itself when it starts with none.</returns>
    internal static string Map(string path, IReadOnlyList<SourceRoot> sourceRoots)
    {
        foreach (var sourceRoot in sourceRoots)
        {
            if (path.StartsWith(sourceRoot.MappedPath, StringComparison.Ordinal))
            {
                var relativePath = path.Substring(sourceRoot.MappedPath.Length).TrimStart(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
                return System.IO.Path.GetFullPath(System.IO.Path.Combine(sourceRoot.Path, relativePath));
            }
        }

        return path;
    }
}
