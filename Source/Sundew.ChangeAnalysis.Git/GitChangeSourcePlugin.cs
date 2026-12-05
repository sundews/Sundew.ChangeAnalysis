// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSourcePlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

[assembly: Sundew.ChangeAnalysis.Plugins.ChangeSourcePlugin(Sundew.ChangeAnalysis.Git.GitChangeSourcePlugin.PluginScheme, typeof(Sundew.ChangeAnalysis.Git.GitChangeSourcePlugin))]

namespace Sundew.ChangeAnalysis.Git;

using System;
using System.IO;
using Sundew.Base;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Plugins;

/// <summary>
/// Git as the change source of a tool, chosen with <c>--since git#&lt;value&gt;</c> or a value on its own.
/// The changes are those between the files on disk, committed or not, and a commit, because the files on disk are what the assemblies were compiled from.
/// The value says which commit:
/// <list type="bullet">
/// <item>A revision on its own, such as <c>origin/main</c>: the commit where the history of the revision and that of the checked out commit part.
/// That gives what a branch changed since it left the other one, whatever has happened there since.</item>
/// <item><c>commit:</c> and a revision: that commit itself, also when it is not on the history of the checked out commit, such as a release that was made from another branch.</item>
/// <item><c>tag:</c> and a pattern, such as <c>tag:v*</c>: the latest tag that matches the pattern and is on the history of the checked out commit, such as the last release.
/// The tags of prereleases are passed over, see <see cref="GitWorkingTreeSinceTag.IsPrerelease"/>.</item>
/// </list>
/// </summary>
public sealed class GitChangeSourcePlugin : IChangeSourcePlugin
{
    /// <summary>
    /// The scheme that chooses git.
    /// </summary>
    public const string PluginScheme = "git";

    /// <summary>
    /// What a value starts with when its revision is the commit itself, and not where the histories part.
    /// </summary>
    public const string CommitPrefix = "commit:";

    /// <summary>
    /// What a value starts with when it is a pattern for the name of a tag.
    /// </summary>
    public const string TagPrefix = "tag:";

    private const string GitDirectoryName = ".git";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <inheritdoc/>
    public string? GetRootDirectory(string path)
    {
        // Git resolves the links of the path it is run in, so the repository is the one above what the path leads to, also when the path through a link is in another repository.
        // The path as it is given is kept when it leads to that same repository.
        var fullPath = Path.GetFullPath(path);
        var logicalRoot = FindRootDirectory(fullPath);
        if (GetRealPath(fullPath) is not { } realPath || PathComparer.Equals(realPath, fullPath) || FindRootDirectory(realPath) is not { } realRoot)
        {
            return logicalRoot;
        }

        return logicalRoot != null && PathComparer.Equals(GetRealPath(logicalRoot) ?? logicalRoot, realRoot) ? logicalRoot : realRoot;
    }

    /// <inheritdoc/>
    public R<IChangeSource, string> Create(string value, string path)
    {
        if (value.Length == 0)
        {
            return R.Error($"A git revision is required after '{PluginScheme}#'.");
        }

        GitChangeSelection selection;
        if (value.StartsWith(TagPrefix, StringComparison.Ordinal))
        {
            var tagPattern = value[TagPrefix.Length..];
            if (tagPattern.Length == 0)
            {
                return R.Error($"A pattern for the name of a tag is required after '{TagPrefix}'.");
            }

            selection = new GitWorkingTreeSinceTag(tagPattern);
        }
        else if (value.StartsWith(CommitPrefix, StringComparison.Ordinal))
        {
            var revision = value[CommitPrefix.Length..];
            if (revision.Length == 0)
            {
                return R.Error($"A git revision is required after '{CommitPrefix}'.");
            }

            selection = new GitWorkingTree(revision);
        }
        else
        {
            selection = new GitWorkingTree(value, true, true);
        }

        IChangeSource changeSource = new GitChangeSource(path, selection);
        return R.Success(changeSource);
    }

    private static string? FindRootDirectory(string fullPath)
    {
        // The directory of a repository has .git as a directory, and a worktree or a submodule has it as a file.
        for (var directory = fullPath; !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            var gitPath = Path.Combine(directory, GitDirectoryName);
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return directory;
            }
        }

        return null;
    }

    private static string? GetRealPath(string fullPath, int depth = 0)
    {
        // Each directory of the path that is a link, such as a symbolic link or a junction, is replaced by what it leads to, which may go through links itself.
        const int MaximumDepth = 40;
        if (depth > MaximumDepth)
        {
            return null;
        }

        var pathRoot = Path.GetPathRoot(fullPath) ?? string.Empty;
        var current = pathRoot;
        try
        {
            foreach (var name in fullPath[pathRoot.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, name);
                var directory = new DirectoryInfo(current);
                if (directory.Exists && directory.LinkTarget != null && directory.ResolveLinkTarget(true) is { } target)
                {
                    if (GetRealPath(Path.TrimEndingDirectorySeparator(target.FullName), depth + 1) is not { } realTarget)
                    {
                        return null;
                    }

                    current = realTarget;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return Path.TrimEndingDirectorySeparator(current);
    }
}