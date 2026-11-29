// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeBase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// What a set of changes is relative to: the version of the code base that the changes start from, such as a commit.
/// An analysis that says something about the changes since a release needs to know which release that was.
/// </summary>
/// <param name="Id">What identifies the base in its change source, such as the id of a commit.</param>
/// <param name="Name">The name the base was asked for or found by, such as a branch or the tag of a release, or <c>null</c> when it has none.</param>
public sealed record ChangeBase(string Id, string? Name = null);
