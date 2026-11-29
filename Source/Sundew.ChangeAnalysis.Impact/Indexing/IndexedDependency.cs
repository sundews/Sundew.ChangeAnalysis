// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedDependency.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A dependency between two symbols of an indexed project: when the symbol that is depended on is impacted, so is the dependent.
/// </summary>
/// <param name="Dependent">The position in <see cref="ProjectIndex.Symbols"/> of the symbol that depends on the other symbol.</param>
/// <param name="DependsOn">The position in <see cref="ProjectIndex.Symbols"/> of the symbol that is depended on.</param>
/// <param name="Kind">The way the dependent depends on the other symbol.</param>
public readonly record struct IndexedDependency(int Dependent, int DependsOn, DependencyKind Kind);
