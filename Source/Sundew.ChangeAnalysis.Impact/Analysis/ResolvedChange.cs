// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ResolvedChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

/// <summary>
/// A node that a change affects directly.
/// </summary>
/// <param name="Node">The node.</param>
/// <param name="Kind">The way the change affects the symbol of the node.</param>
/// <param name="FilePath">The path of the changed file.</param>
/// <param name="IsPropagated">A value indicating whether the node did not change itself, and is affected because a member that overrode, hid or implemented it was removed.</param>
internal readonly record struct ResolvedChange(int Node, SymbolChangeKind Kind, string FilePath, bool IsPropagated = false);
