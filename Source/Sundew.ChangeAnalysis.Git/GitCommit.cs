// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitCommit.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

/// <summary>
/// Selects the changes that a single commit made: the difference between the commit and its first parent.
/// </summary>
/// <param name="Revision">The revision of the commit, such as a commit id, <c>HEAD</c> or the name of a branch or a tag.</param>
public sealed record GitCommit(string Revision);
