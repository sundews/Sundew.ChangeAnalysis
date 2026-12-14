// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Gets changes from a git repository: the delta of one or more commits, of a range of commits or of the working tree.
/// A change carries the text of the file before and after it, read from the objects of the repository,
/// so the commits do not have to be the ones that are checked out.
/// The changes say what they are relative to: the commit that each selection starts from, and the name it was asked for or found by.
/// It runs the git command line, which therefore has to be installed.
/// It also writes the files of a base of its changes, from an archive of its commit, see <see cref="WriteTreeAsync"/>.
/// </summary>
public sealed class GitChangeSource : IChangeSource, ITreeSource
{
    private const string Head = GitCommitRange.Head;
    private const string BlobType = "blob";
    private const string ParentHeader = "parent ";
    private const string FirstParentSuffix = "^";
    private const string TagReferencePrefix = "refs/tags/";

    private readonly string repositoryPath;
    private readonly GitChangeSourceOptions options;
    private readonly ValueArray<GitChangeSelection> selections;

    /// <summary>
    /// Initializes a new instance of the <see cref="GitChangeSource"/> class.
    /// </summary>
    /// <param name="repositoryPath">The path of the repository or of a directory inside of it.</param>
    /// <param name="selections">The changes to get, which are added up. Without a selection it is what is not committed in the working tree.</param>
    public GitChangeSource(string repositoryPath, params GitChangeSelection[] selections)
        : this(repositoryPath, GitChangeSourceOptions.Default, selections)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GitChangeSource"/> class.
    /// </summary>
    /// <param name="repositoryPath">The path of the repository or of a directory inside of it.</param>
    /// <param name="options">The options.</param>
    /// <param name="selections">The changes to get, which are added up. Without a selection it is what is not committed in the working tree.</param>
    public GitChangeSource(string repositoryPath, GitChangeSourceOptions options, params GitChangeSelection[] selections)
    {
        this.repositoryPath = repositoryPath;
        this.options = options;
        this.selections = selections.Length == 0 ? new GitChangeSelection[] { new GitWorkingTree() } : selections;
    }

    /// <summary>
    /// Gets the changes.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes, or a <see cref="GitError"/> that tells why they could not be determined.</returns>
    public async ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default)
    {
        var executable = GitExecutable.Find(this.options.GitExecutable);
        if (executable == null)
        {
            return R.Error<ChangeSourceError>(GitError._GitNotFound(this.options.GitExecutable));
        }

        var rootResult = await new GitCommandLine(executable, this.repositoryPath).RunAsync(null, cancellationToken, "rev-parse", "--show-toplevel").ConfigureAwait(false);
        if (!rootResult.TryGet(out var rootCommandResult, out var rootError))
        {
            return R.Error<ChangeSourceError>(rootError);
        }

        if (rootCommandResult.ExitCode != 0)
        {
            return R.Error<ChangeSourceError>(GitError._NotARepository(this.repositoryPath));
        }

        // Git tells paths relative to the root of the repository, so that is where it is run from here on.
        var root = Path.GetFullPath(rootCommandResult.GetText().Trim());
        var git = new GitCommandLine(executable, root);
        var fileChanges = new List<FileChange>();
        var bases = new List<ChangeBase>();
        foreach (var selection in this.selections)
        {
            var result = await this.GetChangesAsync(git, root, selection, cancellationToken).ConfigureAwait(false);
            if (!result.TryGet(out var changesOfSelection, out var error))
            {
                return R.Error<ChangeSourceError>(error);
            }

            fileChanges.AddRange(changesOfSelection.FileChanges);
            bases.Add(changesOfSelection.Base);
        }

        return R.Success(new ChangeSet(fileChanges.ToValueArray(), bases.ToValueArray()) { RootDirectory = root });
    }

    /// <summary>
    /// Writes the files of the commit of a base into a directory, as <c>git archive</c> gives them: the files that git tracks, without the contents of submodules,
    /// and without the files that <c>.gitattributes</c> marks with <c>export-ignore</c>. A symbolic link that cannot be created is left out.
    /// </summary>
    /// <param name="changeBase">The base, whose id is that of a commit or a tree.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of files that were written, or a <see cref="GitError"/> that tells why they could not be written.</returns>
    public async ValueTask<R<int, ChangeSourceError>> WriteTreeAsync(ChangeBase changeBase, string directory, CancellationToken cancellationToken = default)
    {
        var executable = GitExecutable.Find(this.options.GitExecutable);
        if (executable == null)
        {
            return R.Error<ChangeSourceError>(GitError._GitNotFound(this.options.GitExecutable));
        }

        // A revision that starts with a dash would be taken for an option.
        if (changeBase.Id.StartsWith('-'))
        {
            return R.Error<ChangeSourceError>(GitError._UnknownRevision(changeBase.Id));
        }

        // Git archives the directory it runs in, so it runs in the root of the repository.
        var rootResult = await new GitCommandLine(executable, this.repositoryPath).RunAsync(null, cancellationToken, "rev-parse", "--show-toplevel").ConfigureAwait(false);
        if (!rootResult.TryGet(out var rootCommandResult, out var rootError))
        {
            return R.Error<ChangeSourceError>(rootError);
        }

        if (rootCommandResult.ExitCode != 0)
        {
            return R.Error<ChangeSourceError>(GitError._NotARepository(this.repositoryPath));
        }

        var fullDirectory = Path.GetFullPath(directory);
        var fileCount = 0;
        try
        {
            Directory.CreateDirectory(fullDirectory);
            var result = await new GitCommandLine(executable, Path.GetFullPath(rootCommandResult.GetText().Trim())).StreamAsync(
                async (stream, token) => fileCount = await ExtractAsync(stream, fullDirectory, token).ConfigureAwait(false),
                cancellationToken,
                "archive",
                "--format=tar",
                changeBase.Id).ConfigureAwait(false);
            if (!result.TryGet(out var commandResult, out var error))
            {
                return R.Error<ChangeSourceError>(error);
            }

            return commandResult.ExitCode == 0 ? R.Success(fileCount) : R.Error<ChangeSourceError>(commandResult.ToError());
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
        {
            return R.Error<ChangeSourceError>(GitError._TreeNotWritten(changeBase.Id, fullDirectory, exception.Message));
        }
    }

    private static async Task<int> ExtractAsync(Stream archive, string directory, CancellationToken cancellationToken)
    {
        // The entries are read as git writes them, and each file is written where its path below the directory says, which no path may leave.
        var root = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        var fileCount = 0;

        // The archive is left open for git to write its padding to, which is read after the last entry.
        await using var reader = new TarReader(archive, leaveOpen: true);
        while (await reader.GetNextEntryAsync(false, cancellationToken).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.SymbolicLink))
            {
                continue;
            }

            var path = Path.GetFullPath(Path.Combine(root, entry.Name));
            if (!path.StartsWith(root, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"The archive has the path '{entry.Name}', which is outside of the directory.");
            }

            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (entry.EntryType == TarEntryType.SymbolicLink)
            {
                try
                {
                    File.CreateSymbolicLink(path, entry.LinkName);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Windows only lets a user with the right create symbolic links, and a link is rarely what a project needs to be read.
                }

                continue;
            }

            await entry.ExtractToFileAsync(path, true, cancellationToken).ConfigureAwait(false);
            fileCount++;
        }

        return fileCount;
    }

    private static async Task<R<string, GitError>> ResolveCommitAsync(GitCommandLine git, string revision, CancellationToken cancellationToken)
    {
        // A revision that starts with a dash would be taken for an option.
        if (revision.StartsWith('-'))
        {
            return R.Error(GitError._UnknownRevision(revision));
        }

        var result = await git.RunAsync(null, cancellationToken, "rev-parse", "--verify", "--quiet", revision + "^{commit}").ConfigureAwait(false);
        if (!result.TryGet(out var commandResult, out var error))
        {
            return R.Error(error);
        }

        return commandResult.ExitCode == 0 ? R.Success(commandResult.GetText().Trim()) : R.Error(GitError._UnknownRevision(revision));
    }

    private static Task<R<string, GitError>> GetEmptyTreeAsync(GitCommandLine git, CancellationToken cancellationToken)
    {
        // The id of the tree without files, which is what the first commit of a repository is compared to.
        return GetTrimmedTextAsync(git, string.Empty, cancellationToken, "hash-object", "-t", "tree", "--stdin");
    }

    private static async Task<R<string, GitError>> GetTrimmedTextAsync(GitCommandLine git, string? input, CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await git.RunAsync(input, cancellationToken, arguments).ConfigureAwait(false);
        if (!result.TryGet(out var commandResult, out var error))
        {
            return R.Error(error);
        }

        return commandResult.ExitCode == 0 ? R.Success(commandResult.GetText().Trim()) : R.Error(commandResult.ToError());
    }

    private static async Task<R<(string OldRevision, string? NewRevision, string? BaseName), GitError>> ResolveAsync(GitCommandLine git, GitCommit commit, CancellationToken cancellationToken)
    {
        var commitResult = await ResolveCommitAsync(git, commit.Revision, cancellationToken).ConfigureAwait(false);
        if (!commitResult.TryGet(out var commitId, out var commitError))
        {
            return R.Error(commitError);
        }

        var parentResult = await git.RunAsync(null, cancellationToken, "rev-parse", "--verify", "--quiet", commitId + "^1").ConfigureAwait(false);
        if (!parentResult.TryGet(out var parentCommandResult, out var parentError))
        {
            return R.Error(parentError);
        }

        if (parentCommandResult.ExitCode == 0)
        {
            return R.Success((parentCommandResult.GetText().Trim(), (string?)commitId, (string?)(commit.Revision + FirstParentSuffix)));
        }

        // A commit without a parent is the first commit, unless the repository is a shallow clone: then the commit names a parent that the repository does not have.
        var commitObjectResult = await git.GetTextAsync(cancellationToken, "cat-file", "commit", commitId).ConfigureAwait(false);
        if (!commitObjectResult.TryGet(out var commitObject, out var commitObjectError))
        {
            return R.Error(commitObjectError);
        }

        if (commitObject.Split('\n').TakeWhile(x => x.Length > 0).Any(x => x.StartsWith(ParentHeader, StringComparison.Ordinal)))
        {
            return R.Error(GitError._MissingHistory(commit.Revision));
        }

        var emptyTreeResult = await GetEmptyTreeAsync(git, cancellationToken).ConfigureAwait(false);
        return emptyTreeResult.TryGet(out var emptyTree, out var emptyTreeError) ? R.Success((emptyTree, (string?)commitId, (string?)null)) : R.Error(emptyTreeError);
    }

    private static async Task<R<(string OldRevision, string? NewRevision, string? BaseName), GitError>> ResolveAsync(GitCommandLine git, GitCommitRange commitRange, CancellationToken cancellationToken)
    {
        var fromResult = await ResolveCommitAsync(git, commitRange.From, cancellationToken).ConfigureAwait(false);
        if (!fromResult.TryGet(out var from, out var fromError))
        {
            return R.Error(fromError);
        }

        var toResult = await ResolveCommitAsync(git, commitRange.To, cancellationToken).ConfigureAwait(false);
        if (!toResult.TryGet(out var to, out var toError))
        {
            return R.Error(toError);
        }

        if (!commitRange.FromMergeBase)
        {
            return R.Success((from, (string?)to, (string?)commitRange.From));
        }

        var mergeBaseResult = await GetTrimmedTextAsync(git, null, cancellationToken, "merge-base", from, to).ConfigureAwait(false);
        return mergeBaseResult.TryGet(out var mergeBase, out var mergeBaseError) ? R.Success((mergeBase, (string?)to, (string?)commitRange.From)) : R.Error(mergeBaseError);
    }

    private static async Task<R<(string OldRevision, string? NewRevision, string? BaseName), GitError>> ResolveAsync(GitCommandLine git, GitWorkingTree workingTree, CancellationToken cancellationToken)
    {
        var sinceResult = await ResolveCommitAsync(git, workingTree.Since, cancellationToken).ConfigureAwait(false);
        if (sinceResult.TryGet(out var since, out var sinceError))
        {
            if (!workingTree.SinceMergeBase)
            {
                return R.Success((since, (string?)null, (string?)workingTree.Since));
            }

            var mergeBaseResult = await GetTrimmedTextAsync(git, null, cancellationToken, "merge-base", since, Head).ConfigureAwait(false);
            return mergeBaseResult.TryGet(out var mergeBase, out var mergeBaseError) ? R.Success((mergeBase, (string?)null, (string?)workingTree.Since)) : R.Error(mergeBaseError);
        }

        if (sinceError is not GitError.UnknownRevision || workingTree.Since != Head)
        {
            return R.Error(sinceError);
        }

        // A repository without commits has no HEAD yet, so everything in the working tree is new.
        var emptyTreeResult = await GetEmptyTreeAsync(git, cancellationToken).ConfigureAwait(false);
        return emptyTreeResult.TryGet(out var emptyTree, out var emptyTreeError) ? R.Success((emptyTree, (string?)null, (string?)null)) : R.Error(emptyTreeError);
    }

    private static async Task<R<(string OldRevision, string? NewRevision, string? BaseName), GitError>> ResolveAsync(GitCommandLine git, GitWorkingTreeSinceTag sinceTag, CancellationToken cancellationToken)
    {
        // A pattern that starts with a dash would be taken for an option.
        if (sinceTag.TagPattern.Length == 0 || sinceTag.TagPattern.StartsWith('-'))
        {
            return R.Error(GitError._NoMatchingTag(sinceTag.TagPattern));
        }

        // The tags on the history of the checked out commit, the highest version first. A repository without commits has neither, and git fails for it.
        // Git sorts a version with a suffix after the same version without one, unless it is told that a suffix that starts with a dash is a prerelease.
        var tagsResult = await git.RunAsync(null, cancellationToken, "-c", "versionsort.suffix=-", "tag", "--list", "--merged", Head, "--sort=-version:refname", sinceTag.TagPattern).ConfigureAwait(false);
        if (!tagsResult.TryGet(out var tagsCommandResult, out var tagsError))
        {
            return R.Error(tagsError);
        }

        var tags = tagsCommandResult.ExitCode == 0 ? tagsCommandResult.GetText().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        var tag = tags.FirstOrDefault(x => !sinceTag.SkipPrereleases || !GitWorkingTreeSinceTag.IsPrerelease(x));
        if (tag == null)
        {
            return R.Error(tags.Length == 0 ? GitError._NoMatchingTag(sinceTag.TagPattern) : GitError._OnlyPrereleaseTags(sinceTag.TagPattern));
        }

        // A branch can have the name of a tag, so the tag is asked for as a tag.
        var commitResult = await ResolveCommitAsync(git, TagReferencePrefix + tag, cancellationToken).ConfigureAwait(false);
        return commitResult.TryGet(out var commit, out var commitError) ? R.Success((commit, (string?)null, (string?)tag)) : R.Error(commitError);
    }

    private static List<(char Status, string OldPath, string Path)> ParseNameStatus(string nameStatus)
    {
        // Each entry is a status followed by a path, or by two paths for a rename or a copy, and each of them ends with a null character.
        var entries = new List<(char Status, string OldPath, string Path)>();
        var fields = nameStatus.Split('\0');
        var index = 0;
        while (index < fields.Length && fields[index].Length > 0)
        {
            var status = fields[index++][0];
            var hasTwoPaths = status is 'R' or 'C';
            if (index + (hasTwoPaths ? 1 : 0) >= fields.Length)
            {
                break;
            }

            var oldPath = fields[index++];
            entries.Add((status, oldPath, hasTwoPaths ? fields[index++] : oldPath));
        }

        return entries;
    }

    private static string?[] ParseObjects(byte[] output, int count)
    {
        // For each object that was asked for there is a line with its id, type and size, followed by its content and a line feed,
        // or a line that says that it is missing.
        var texts = new string?[count];
        var position = 0;
        for (var index = 0; index < count && position < output.Length; index++)
        {
            var endOfLine = Array.IndexOf(output, (byte)'\n', position);
            if (endOfLine < 0)
            {
                break;
            }

            var header = Encoding.UTF8.GetString(output, position, endOfLine - position).Split(' ');
            position = endOfLine + 1;
            if (header.Length != 3 || !int.TryParse(header[2], out var size))
            {
                continue;
            }

            if (header[1] == BlobType && position + size <= output.Length)
            {
                texts[index] = Decode(output, position, size);
            }

            position += size + 1;
        }

        return texts;
    }

    private static string Decode(byte[] bytes, int index, int count)
    {
        using var reader = new StreamReader(new MemoryStream(bytes, index, count), Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    private static async Task<string?> ReadFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<R<(List<FileChange> FileChanges, ChangeBase Base), GitError>> GetChangesAsync(GitCommandLine git, string root, GitChangeSelection selection, CancellationToken cancellationToken)
    {
        var revisionsResult = await (selection switch
        {
            GitCommit commit => ResolveAsync(git, commit, cancellationToken),
            GitCommitRange commitRange => ResolveAsync(git, commitRange, cancellationToken),
            GitWorkingTree workingTree => ResolveAsync(git, workingTree, cancellationToken),
            GitWorkingTreeSinceTag sinceTag => ResolveAsync(git, sinceTag, cancellationToken),
        }).ConfigureAwait(false);
        if (!revisionsResult.TryGet(out var revisions, out var revisionsError))
        {
            return R.Error(revisionsError);
        }

        var (oldRevision, newRevision, baseName) = revisions;
        var nameStatusResult = await (newRevision == null
            ? git.GetTextAsync(cancellationToken, "diff", "--name-status", "-z", "--find-renames", oldRevision, "--")
            : git.GetTextAsync(cancellationToken, "diff", "--name-status", "-z", "--find-renames", oldRevision, newRevision, "--")).ConfigureAwait(false);
        if (!nameStatusResult.TryGet(out var nameStatus, out var nameStatusError))
        {
            return R.Error(nameStatusError);
        }

        // The texts are read from the objects of the repository in a single run of git. The new text of a change of the working tree is what the file contains.
        var entries = ParseNameStatus(nameStatus);
        var objectNames = new List<string>();
        var objectIndices = new List<(int Old, int New)>();
        foreach (var (status, oldPath, path) in entries)
        {
            var oldIndex = -1;
            var newIndex = -1;

            // Each side has text when its own path is that of a text file: a file renamed to another extension has the text it had.
            if (status is not ('A' or 'C') && this.HasText(oldPath))
            {
                oldIndex = objectNames.Count;
                objectNames.Add($"{oldRevision}:{oldPath}");
            }

            if (status != 'D' && newRevision != null && this.HasText(path))
            {
                newIndex = objectNames.Count;
                objectNames.Add($"{newRevision}:{path}");
            }

            objectIndices.Add((oldIndex, newIndex));
        }

        var texts = Array.Empty<string?>();
        if (objectNames.Count > 0)
        {
            var objectsResult = await git.RunAsync(string.Concat(objectNames.Select(x => x + "\n")), cancellationToken, "cat-file", "--batch").ConfigureAwait(false);
            if (!objectsResult.TryGet(out var objectsCommandResult, out var objectsError))
            {
                return R.Error(objectsError);
            }

            if (objectsCommandResult.ExitCode != 0)
            {
                return R.Error(objectsCommandResult.ToError());
            }

            texts = ParseObjects(objectsCommandResult.Output, objectNames.Count);
        }

        var fileChanges = new List<FileChange>();
        for (var index = 0; index < entries.Count; index++)
        {
            var (status, oldPath, path) = entries[index];
            var (oldIndex, newIndex) = objectIndices[index];
            var fullPath = Path.GetFullPath(Path.Combine(root, path));
            var oldText = oldIndex < 0 ? null : texts[oldIndex];
            var text = newIndex >= 0
                ? texts[newIndex]
                : newRevision == null && status != 'D' && this.HasText(path) ? await ReadFileAsync(fullPath, cancellationToken).ConfigureAwait(false) : null;
            fileChanges.Add(status switch
            {
                'A' or 'C' => new AddedFile(fullPath, text),
                'D' => new DeletedFile(fullPath, oldText),
                'R' => new RenamedFile(Path.GetFullPath(Path.Combine(root, oldPath)), fullPath, oldText, text),
                _ => new ModifiedFile(fullPath, oldText, text),
            });
        }

        if (selection is GitWorkingTree { IncludeUntracked: true } or GitWorkingTreeSinceTag { IncludeUntracked: true })
        {
            var untrackedResult = await git.GetTextAsync(cancellationToken, "ls-files", "--others", "--exclude-standard", "-z").ConfigureAwait(false);
            if (!untrackedResult.TryGet(out var untracked, out var untrackedError))
            {
                return R.Error(untrackedError);
            }

            foreach (var path in untracked.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var fullPath = Path.GetFullPath(Path.Combine(root, path));
                fileChanges.Add(new AddedFile(fullPath, this.HasText(path) ? await ReadFileAsync(fullPath, cancellationToken).ConfigureAwait(false) : null));
            }
        }

        return R.Success((fileChanges, new ChangeBase(oldRevision, baseName)));
    }

    private bool HasText(string path)
    {
        return this.options.TextFileExtensions.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase));
    }
}
