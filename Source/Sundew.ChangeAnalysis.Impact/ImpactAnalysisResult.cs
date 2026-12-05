// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAnalysisResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// The result of an impact analysis.
/// </summary>
/// <param name="AffectedSymbols">The symbols that the changes affect directly: the classes, methods and other members whose declarations changed, and, for a removed member, the members of its base types and interfaces that it overrode or implemented, which may be declared in other projects.</param>
/// <param name="ImpactedEntryPoints">The entry points that can reach an affected symbol, ordered by name.</param>
/// <param name="EntryPoints">All entry points of the code base, ordered by name. The ones that are not impacted are those that the changes cannot reach.</param>
/// <param name="UnanalyzedChanges">The changes that could not be related to the code base, such as changes of files that are not C# sources of one of its projects.
/// Whether they impact an entry point is not known, so it is up to the caller to decide what they mean.</param>
public sealed record ImpactAnalysisResult(
    ValueArray<AffectedSymbol> AffectedSymbols,
    ValueArray<ImpactedEntryPoint> ImpactedEntryPoints,
    ValueArray<EntryPoint> EntryPoints,
    ValueArray<FileChange> UnanalyzedChanges);
