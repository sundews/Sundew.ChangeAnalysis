// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitError.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// The reasons a <see cref="GitChangeSource"/> could not get its changes.
/// </summary>
/// <param name="Message">The message that describes the error.</param>
public closed partial record GitError(string Message) : ChangeSourceError(Message)
{
    /// <summary>
    /// Git could not be started.
    /// </summary>
    /// <param name="Executable">The git executable that was tried.</param>
    public sealed partial record GitNotFound(string Executable) : GitError($"Git could not be started as '{Executable}'.");

    /// <summary>
    /// The path is not inside of a git repository.
    /// </summary>
    /// <param name="Path">The path.</param>
    public sealed partial record NotARepository(string Path) : GitError($"'{Path}' is not inside of a git repository.");

    /// <summary>
    /// The repository has no commit of the revision.
    /// </summary>
    /// <param name="Revision">The revision.</param>
    public sealed partial record UnknownRevision(string Revision) : GitError($"The repository has no commit '{Revision}'.");

    /// <summary>
    /// The repository does not have the parent of the commit, because its history was cut off when it was cloned.
    /// </summary>
    /// <param name="Revision">The revision of the commit.</param>
    public sealed partial record MissingHistory(string Revision) : GitError($"The repository does not have the parent of '{Revision}': it is a shallow clone. Fetch more of the history.");

    /// <summary>
    /// The history of the checked out commit has no tag that matches the pattern.
    /// </summary>
    /// <param name="TagPattern">The pattern.</param>
    public sealed partial record NoMatchingTag(string TagPattern) : GitError($"No tag that matches '{TagPattern}' is on the history of the checked out commit. A clone that was made without tags has none: fetch the tags.");

    /// <summary>
    /// The tags on the history of the checked out commit that match the pattern are all those of prereleases, which are passed over.
    /// </summary>
    /// <param name="TagPattern">The pattern.</param>
    public sealed partial record OnlyPrereleaseTags(string TagPattern) : GitError($"The tags that match '{TagPattern}' on the history of the checked out commit are all those of prereleases, which are passed over: there is no release to compare with.");

    /// <summary>
    /// A git command failed.
    /// </summary>
    /// <param name="Arguments">The arguments git was run with.</param>
    /// <param name="ExitCode">The exit code of git.</param>
    /// <param name="Error">What git wrote as the error.</param>
    public sealed partial record CommandFailed(string Arguments, int ExitCode, string Error) : GitError($"'git {Arguments}' failed with exit code {ExitCode}: {Error}");

    /// <summary>
    /// The files of a commit could not be written to a directory.
    /// </summary>
    /// <param name="Revision">The revision of the commit.</param>
    /// <param name="Directory">The directory.</param>
    /// <param name="Reason">Why they could not be written.</param>
    public sealed partial record TreeNotWritten(string Revision, string Directory, string Reason) : GitError($"The files of '{Revision}' could not be written to '{Directory}': {Reason}");
}
