// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GenericEntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.EntryPoints;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// An entry point of an indexed code base whose kind none of the providers of the analysis knows.
/// It is what the index says about the entry point: enough to report it, but not what the provider that found it would make of it.
/// </summary>
/// <param name="Symbol">The id of the symbol that is the entry point.</param>
/// <param name="Name">The name that presents the entry point.</param>
/// <param name="Kind">The kind of the entry point, which is the <see cref="IEntryPointProvider.Kind"/> of the provider that found it.</param>
/// <param name="Values">The values that the provider stored for the entry point.</param>
public sealed record GenericEntryPoint(SymbolId Symbol, string Name, string Kind, ValueArray<string> Values) : EntryPoint(Symbol, Name);
