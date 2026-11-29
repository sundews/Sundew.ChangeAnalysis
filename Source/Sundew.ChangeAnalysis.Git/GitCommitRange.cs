// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitCommitRange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

/// <summary>
/// Selects the changes between two revisions: what the commits after <paramref name="From"/> up to and including <paramref name="To"/> changed altogether.
/// </summary>
/// <param name="From">The revision the changes are relative to, such as the commit before the first commit of interest or the branch that is merged into.</param>
/// <param name="To">The revision that contains the changes.</param>
/// <param name="FromMergeBase">A value indicating whether the changes are relative to the merge base of the two revisions, the commit where their histories part,
/// and not to <paramref name="From"/> itself. That gives what a branch changed since it left <paramref name="From"/>, whatever has happened on <paramref name="From"/> since.</param>
public sealed record GitCommitRange(string From, string To = GitCommitRange.Head, bool FromMergeBase = false)
{
    /// <summary>
    /// The revision that is checked out.
    /// </summary>
    public const string Head = "HEAD";
}
