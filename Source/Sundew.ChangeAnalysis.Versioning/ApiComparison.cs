// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiComparison.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The result of comparing the public API of two versions of an assembly.
/// </summary>
/// <param name="Findings">The differences with their rules, in the order of the ids of the types and of their members.</param>
public sealed record ApiComparison(ValueArray<Finding> Findings)
{
    /// <summary>
    /// Gets the level of the differences, which is the highest level among them.
    /// It is <see cref="ChangeLevel.None"/> when the public API does not differ: the comparison does not see what else differs, such as the bodies of members.
    /// </summary>
    public ChangeLevel Level => this.Findings.Select(x => x.Level).DefaultIfEmpty(ChangeLevel.None).Max();
}
