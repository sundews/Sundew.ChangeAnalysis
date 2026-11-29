// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedEntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Immutable;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// An entry point of an indexed project, as its <see cref="IEntryPointProvider"/> stored it.
/// </summary>
/// <param name="Kind">The kind of the entry point, which is the <see cref="IEntryPointProvider.Kind"/> of the provider that found it.</param>
/// <param name="Symbol">The id of the entry point.</param>
/// <param name="Name">The name that presents the entry point.</param>
/// <param name="Values">The values that the provider creates the entry point from again.</param>
/// <param name="Declaration">The symbol that is the entry point, or <c>null</c> when the code base does not declare the symbol. The entry point is impacted when this symbol is.</param>
/// <param name="Dependencies">The ids of the symbols the entry point depends on without referencing them in code. The entry point is impacted when one of them is.</param>
public sealed record IndexedEntryPoint(
    string Kind,
    SymbolId Symbol,
    string Name,
    ImmutableArray<string> Values,
    CodeSymbol? Declaration,
    ImmutableArray<SymbolId> Dependencies);
