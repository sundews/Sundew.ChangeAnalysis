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
/// look for are copied above the copy as well, so that the two sides differ by their own files only.
/// </summary>
internal sealed class BaseTree : IDisposable
{
    private const string GlobalJsonFileName = "global.json";
    private const string SolutionExtension = ".sln";
    private const string XmlSolutionExtension = ".slnx";
    private static readonly string[] AncestorFileNames = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", GlobalJsonFileName];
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
        // The copy has the name of the repository, in a folder of its own, above which the files that MSBuild looks for above the repository are copied.
        var container = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N"));
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(rootDirectory));
        var tree = new BaseTree(container, Path.Combine(container, name.Length == 0 ? "repository" : name));
        try
        {
            var result = await treeSource.WriteTreeAsync(changeBase, tree.Directory, cancellationToken).ConfigureAwait(false);
            if (!result.TryGet(out _, out var error))
            {
                tree.Dispose();
                return R.Error($"The files of {description} could not be copied, so its projects cannot be evaluated: {error.Message}");
            }

            tree.ReplaceGlobalJsonFiles(rootDirectory, description);
            tree.CopyAncestorFiles(rootDirectory, description);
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

    private void CopyAncestorFiles(string rootDirectory, string description)
    {
        // MSBuild and the SDK look for these files in the folders above a project, so the nearest one above the repository is above the copy as well, when the root of the repository has none.
        var copied = new List<string>();
        foreach (var fileName in AncestorFileNames)
        {
            if (File.Exists(Path.Combine(rootDirectory, fileName)))
            {
                continue;
            }

            for (var directory = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(rootDirectory)); directory != null; directory = Path.GetDirectoryName(directory))
            {
                var path = Path.Combine(directory, fileName);
                if (File.Exists(path))
                {
                    File.Copy(path, Path.Combine(this.container, fileName), true);
                    copied.Add(path);
                    break;
                }
            }
        }

        if (copied.Count > 0)
        {
            this.notes.Add($"The copy of {description} is evaluated with the files above the repository that MSBuild finds for it as well, copied above the copy: {string.Join(", ", copied)}. What they import by a relative path is not copied.");
        }
    }
}
