// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BaseTree.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// A copy of the files of the repository as they were at the base of the changes, in a temporary folder that is deleted with it, for MSBuild to evaluate the projects at the base.
/// The copy is evaluated with the SDK that the repository chooses now: its global.json files replace those of the base, and the files above the repository that MSBuild and the SDK
/// look for, and the NuGet.Config files above it that NuGet reads, are copied as many folders above the copy as they are above the repository, so that the two sides differ by their own files only.
/// </summary>
internal sealed class BaseTree : IDisposable
{
    private const string GlobalJsonFileName = "global.json";
    private const string SolutionExtension = ".sln";
    private const string XmlSolutionExtension = ".slnx";
    private static readonly string[] AncestorFileNames = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", GlobalJsonFileName];

    // NuGet reads the first of these that a folder has, in this order, on a file system that tells the case of names apart.
    private static readonly string[] NuGetConfigFileNames = ["nuget.config", "NuGet.config", "NuGet.Config"];
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string container;
    private readonly List<string> notes = [];

    private BaseTree(string container, string directory)
    {
        this.container = container;
        this.Directory = directory;
    }

    /// <summary>
    /// Gets the directory of the copy, which is the root of the repository as it was.
    /// </summary>
    public string Directory { get; }

    /// <summary>
    /// Gets what differs between the copy and the repository besides the changes, such as the global.json files that were replaced, or submodules, which the copy does not have.
    /// </summary>
    public IReadOnlyList<string> Notes => this.notes;

    /// <summary>
    /// Writes a copy of the repository at a base into a new temporary folder.
    /// </summary>
    /// <param name="treeSource">What writes the files of the base.</param>
    /// <param name="changeBase">The base.</param>
    /// <param name="description">How the base is described in a note, such as the name of its tag and its commit.</param>
    /// <param name="rootDirectory">The root directory of the repository as it is.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The copy, or why it could not be written.</returns>
    public static async Task<R<BaseTree, string>> WriteAsync(ITreeSource treeSource, ChangeBase changeBase, string description, string rootDirectory, CancellationToken cancellationToken)
    {
        // The copy has the name of the repository, in a folder of its own, above which the files that MSBuild, the SDK and NuGet look for above the repository are copied, each as many folders
        // above the copy as it is above the repository, so that NuGet merges the NuGet.Config files in the same order. The folders between have the names of those above the repository.
        var container = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N"));
        var root = Path.TrimEndingDirectorySeparator(rootDirectory);
        var name = Path.GetFileName(root);
        var ancestorFiles = FindAncestorFiles(root);
        var folders = new List<string> { name.Length == 0 ? "repository" : name };
        var ancestor = root;
        var levels = ancestorFiles.Select(x => x.Level).DefaultIfEmpty(1).Max();
        for (var level = 1; level < levels; level++)
        {
            ancestor = Path.GetDirectoryName(ancestor)!;
            folders.Insert(0, Path.GetFileName(ancestor));
        }

        var tree = new BaseTree(container, Path.Combine([container, .. folders]));
        try
        {
            var result = await treeSource.WriteTreeAsync(changeBase, tree.Directory, cancellationToken).ConfigureAwait(false);
            if (!result.TryGet(out _, out var error))
            {
                tree.Dispose();
                return R.Error($"The files of {description} could not be copied, so its projects cannot be evaluated: {error.Message}");
            }

            tree.ReplaceGlobalJsonFiles(rootDirectory, description);
            tree.CopyAncestorFiles(ancestorFiles, root, description);
            if (File.Exists(Path.Combine(rootDirectory, ".gitmodules")))
            {
                tree.notes.Add($"The repository has submodules, whose files the copy of {description} does not have, so a project in a submodule, or what a project imports from one, is not evaluated at the base.");
            }

            if (ReadText(Path.Combine(rootDirectory, ".gitattributes")) is { } attributes && attributes.Contains("export-ignore", StringComparison.Ordinal))
            {
                tree.notes.Add($"The .gitattributes of the repository marks files with export-ignore, which the copy of {description} does not have, so a project that reads them is evaluated without them at the base.");
            }

            return R.Success(tree);
        }
        catch
        {
            tree.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets the path in the copy of a path of the repository: the same file or folder, or, for a solution that the base did not have, the solution of the same name in the other format,
    /// such as Shop.sln for Shop.slnx, which a note tells. Otherwise the base did not have it, which a note tells as well.
    /// </summary>
    /// <param name="relativePath">The path relative to the root of the repository.</param>
    /// <param name="description">How the base is described in a note.</param>
    /// <returns>The path in the copy, or <c>null</c> when the base did not have it.</returns>
    public string? Map(string relativePath, string description)
    {
        var path = Path.GetFullPath(Path.Combine(this.Directory, relativePath));
        if (File.Exists(path) || System.IO.Directory.Exists(path))
        {
            return path;
        }

        // A solution that was moved to the other format, such as from .sln to .slnx, is the same solution.
        var shownPath = relativePath.Replace(Path.DirectorySeparatorChar, '/');
        var extension = Path.GetExtension(path);
        var otherExtension = string.Equals(extension, SolutionExtension, StringComparison.OrdinalIgnoreCase)
            ? XmlSolutionExtension
            : string.Equals(extension, XmlSolutionExtension, StringComparison.OrdinalIgnoreCase) ? SolutionExtension : null;
        if (otherExtension != null && Path.ChangeExtension(path, otherExtension) is var otherPath && File.Exists(otherPath))
        {
            this.notes.Add($"{shownPath} was not there at {description}, so the projects at the base are those of {Path.GetFileName(otherPath)}, the solution of the same name then.");
            return otherPath;
        }

        this.notes.Add($"{shownPath} was not there at {description}, so the projects at the base are those of it that were there then, by their paths: which other projects the base packed is not known, and none of them is counted as removed.");
        return null;
    }

    /// <summary>
    /// Gets the directory in the copy of a directory of the repository, or the nearest one above it that the base had, and the root of the copy at the latest.
    /// </summary>
    /// <param name="relativeDirectory">The directory relative to the root of the repository.</param>
    /// <returns>The full path of the directory in the copy.</returns>
    public string GetNearestDirectory(string relativeDirectory)
    {
        var root = Path.GetFullPath(this.Directory);
        var directory = Path.GetFullPath(Path.Combine(root, relativeDirectory));
        while (directory.Length > root.Length && !System.IO.Directory.Exists(directory))
        {
            directory = Path.GetDirectoryName(directory) ?? root;
        }

        return directory.Length < root.Length || !directory.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? root : directory;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!System.IO.Directory.Exists(this.container))
        {
            return;
        }

        try
        {
            // Files that were read-only in the repository are read-only in the copy as well, which keeps them from being deleted on Windows.
            foreach (var file in System.IO.Directory.EnumerateFiles(this.container, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(this.container, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file that is still open, such as by a node of MSBuild that is ending, leaves the folder to the cleanup of the system.
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<string> FindGlobalJsonFiles(string directory)
    {
        // The global.json files below the root, except in the output of builds and in hidden folders, such as .git.
        var files = new List<string>();
        var directories = new Stack<string>([directory]);
        while (directories.TryPop(out var current))
        {
            try
            {
                files.AddRange(System.IO.Directory.EnumerateFiles(current, GlobalJsonFileName).Select(x => Path.GetRelativePath(directory, x)));
                foreach (var subdirectory in System.IO.Directory.EnumerateDirectories(current))
                {
                    var name = Path.GetFileName(subdirectory);
                    if (!name.StartsWith('.') && !OutputDirectoryNames.Contains(name, StringComparer.OrdinalIgnoreCase) && new DirectoryInfo(subdirectory).LinkTarget == null)
                    {
                        directories.Push(subdirectory);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read is passed over.
            }
        }

        return files;
    }

    private static List<(int Level, string Path)> FindAncestorFiles(string rootDirectory)
    {
        // MSBuild and the SDK take the nearest of each file above a project, which the root of the repository stops when it has one, while NuGet reads every NuGet.Config file above the project.
        var files = new List<(int Level, string Path)>();
        var fileNames = AncestorFileNames.Where(x => !File.Exists(Path.Combine(rootDirectory, x))).ToList();
        var level = 0;
        for (var directory = Path.GetDirectoryName(rootDirectory); directory != null; directory = Path.GetDirectoryName(directory))
        {
            level++;
            foreach (var fileName in fileNames.ToList())
            {
                var path = Path.Combine(directory, fileName);
                if (File.Exists(path))
                {
                    files.Add((level, path));
                    fileNames.Remove(fileName);
                }
            }

            if (FindNuGetConfig(directory) is { } configPath)
            {
                files.Add((level, configPath));
            }
        }

        return files;
    }

    private static string? FindNuGetConfig(string directory)
    {
        foreach (var fileName in NuGetConfigFileNames)
        {
            var path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                // On a file system that ignores the case of names, the file is found by any of them, and keeps its own in the copy.
                return System.IO.Directory.EnumerateFiles(directory, fileName).FirstOrDefault() ?? path;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return path;
            }
        }

        return null;
    }

    private static bool IsAbove(string directory, string path)
    {
        var relativePath = Path.GetRelativePath(directory, path);
        return relativePath != ".." && !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relativePath);
    }

    private void ReplaceGlobalJsonFiles(string rootDirectory, string description)
    {
        // The SDK that a global.json of the base chose may not be installed, and another SDK evaluates projects differently, so the base is evaluated with the global.json files of now.
        var baseFiles = FindGlobalJsonFiles(this.Directory);
        var files = FindGlobalJsonFiles(rootDirectory);
        var replaced = new List<string>();
        foreach (var file in baseFiles.Union(files, PathComparer).Order(StringComparer.Ordinal))
        {
            var basePath = Path.Combine(this.Directory, file);
            var path = Path.Combine(rootDirectory, file);
            var baseText = ReadText(basePath);
            var text = ReadText(path);
            if (string.Equals(baseText, text, StringComparison.Ordinal))
            {
                continue;
            }

            if (text == null)
            {
                File.Delete(basePath);
            }
            else
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(basePath)!);
                File.WriteAllText(basePath, text);
            }

            replaced.Add(file.Replace(Path.DirectorySeparatorChar, '/'));
        }

        if (replaced.Count > 0)
        {
            this.notes.Add($"The projects at {description} are evaluated with the global.json files of the repository as it is now, so that both are evaluated with the same SDK: {string.Join(", ", replaced)} differed.");
        }
    }

    private void CopyAncestorFiles(IReadOnlyList<(int Level, string Path)> files, string rootDirectory, string description)
    {
        foreach (var (level, path) in files)
        {
            var directory = this.Directory;
            for (var index = 0; index < level; index++)
            {
                directory = Path.GetDirectoryName(directory)!;
            }

            System.IO.Directory.CreateDirectory(directory);
            File.Copy(path, Path.Combine(directory, Path.GetFileName(path)), true);
        }

        if (files.Count > 0)
        {
            this.notes.Add($"The copy of {description} is evaluated and restored with the files above the repository that MSBuild, the SDK and NuGet find for it as well, copied as far above the copy: {string.Join(", ", files.Select(x => x.Path))}. What they import or name by a relative path is not copied.");
        }

        // NuGet reads the NuGet.Config files above the temporary folder of the copy as well, which a restore of the repository does not read, unless they are above the repository too.
        var aboveContainer = new List<string>();
        for (var directory = Path.GetDirectoryName(this.container); directory != null; directory = Path.GetDirectoryName(directory))
        {
            if (FindNuGetConfig(directory) is { } configPath && !IsAbove(directory, rootDirectory))
            {
                aboveContainer.Add(configPath);
            }
        }

        if (aboveContainer.Count > 0)
        {
            this.notes.Add($"The copy of {description} is restored with the NuGet.Config files above its temporary folder as well, which a restore of the repository does not read: {string.Join(", ", aboveContainer)}.");
        }
    }
}
