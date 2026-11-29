// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitWorkingTreeSinceTag.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

/// <summary>
/// Selects the changes of the working tree since a tag that is found by its name, such as the tag of the last release:
/// what differs between the files on disk and the latest tag that matches a pattern and is on the history of the commit that is checked out.
/// The latest tag is the one whose name is the highest version, the way <c>git tag --sort=version:refname</c> orders the tags, and not the one that was created last.
/// The base of the changes says which tag that is.
/// </summary>
/// <param name="TagPattern">The pattern that the name of the tag matches, the way <c>git tag --list</c> matches it: <c>*</c> stands for any characters,
/// so <c>v*</c> matches <c>v1.2.0</c> and <c>v.17.0.0</c>.</param>
/// <param name="IncludeUntracked">A value indicating whether files that git does not track and does not ignore are included as added files.</param>
public sealed record GitWorkingTreeSinceTag(string TagPattern, bool IncludeUntracked = true);
