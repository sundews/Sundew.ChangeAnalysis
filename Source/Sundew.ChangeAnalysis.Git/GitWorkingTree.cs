// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitWorkingTree.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

/// <summary>
/// Selects the changes of the working tree: what differs between the files on disk and a revision, whether it is committed, staged or neither.
/// The files on disk are what a build compiles, so this is the selection that fits a code base that is analyzed from what its build compiled.
/// </summary>
/// <param name="Since">The revision the changes are relative to. With <c>HEAD</c> the changes are what is not committed.</param>
/// <param name="IncludeUntracked">A value indicating whether files that git does not track and does not ignore are included as added files.</param>
/// <param name="SinceMergeBase">A value indicating whether the changes are relative to the merge base of <paramref name="Since"/> and <c>HEAD</c>, the commit where their histories part,
/// and not to <paramref name="Since"/> itself. That gives what a branch changed since it left <paramref name="Since"/>, whatever has happened on <paramref name="Since"/> since.
/// It makes no difference when <paramref name="Since"/> is a commit that <c>HEAD</c> descends from.</param>
public sealed record GitWorkingTree(string Since = GitCommitRange.Head, bool IncludeUntracked = true, bool SinceMergeBase = false);
