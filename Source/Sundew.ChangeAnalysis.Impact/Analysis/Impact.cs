// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Impact.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using Sundew.ChangeAnalysis.Impact.Indexing;
using Sundew.DiscriminatedUnions;

/// <summary>
/// What an analysis knows about the impact on a node. It is a struct union, because there is one for every node an analysis reaches:
/// the cases contain no references, so they share their storage and nothing is allocated for them.
/// The default value is <see cref="None"/>, which is what a node that has not been reached has.
/// </summary>
internal readonly partial struct Impact
    : IDefaultCase<Impact.None>,
      ICase<Impact.Changed>,
      ICase<Impact.Dependent>
{
    /// <summary>
    /// The node is not impacted.
    /// </summary>
    internal readonly record struct None;

    /// <summary>
    /// The node is affected by a change.
    /// </summary>
    /// <param name="Change">The index of the change.</param>
    internal readonly record struct Changed(int Change);

    /// <summary>
    /// The node is impacted because it depends on a node that is impacted.
    /// </summary>
    /// <param name="DependsOn">The node that is depended on.</param>
    /// <param name="Kind">The way the node depends on it.</param>
    internal readonly record struct Dependent(int DependsOn, DependencyKind Kind);
}
