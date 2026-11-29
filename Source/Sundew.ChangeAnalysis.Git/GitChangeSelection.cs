// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSelection.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

/// <summary>
/// Selects the changes that a <see cref="GitChangeSource"/> gets from a repository.
/// </summary>
public partial union GitChangeSelection(GitCommit, GitCommitRange, GitWorkingTree, GitWorkingTreeSinceTag);
