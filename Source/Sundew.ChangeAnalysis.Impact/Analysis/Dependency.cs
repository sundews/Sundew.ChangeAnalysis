// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Dependency.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A dependency between two nodes: when the node that is depended on is impacted, so is the dependent.
/// </summary>
/// <param name="Dependent">The node that depends on the other node.</param>
/// <param name="DependsOn">The node that is depended on.</param>
/// <param name="Kind">The way the dependent depends on the other node.</param>
internal readonly record struct Dependency(int Dependent, int DependsOn, DependencyKind Kind);
