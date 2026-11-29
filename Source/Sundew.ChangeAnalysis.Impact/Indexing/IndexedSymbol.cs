// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedSymbol.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Immutable;

/// <summary>
/// A symbol that an indexed project declares or depends on. What is known about a symbol comes from the project that declares it:
/// for a symbol of another assembly only its id, its kind and the type that contains it are set.
/// </summary>
/// <param name="Id">The id of the symbol.</param>
/// <param name="Kind">The kind of the symbol.</param>
/// <param name="Name">The name of the symbol as it is written in C#, including its namespace, containing types and parameter types. It is empty for a symbol of another assembly.</param>
/// <param name="MemberName">The name that a member is found by in its type. It is empty for types, assemblies and the symbols of other assemblies.</param>
/// <param name="ContainingType">The position in <see cref="ProjectIndex.Symbols"/> of the type that contains the symbol, or <see cref="ProjectIndex.None"/>.</param>
/// <param name="BaseType">The position in <see cref="ProjectIndex.Symbols"/> of the base type of a type, or <see cref="ProjectIndex.None"/> when the symbol is not a type or its base type is declared outside of the code base.</param>
/// <param name="Interfaces">The positions in <see cref="ProjectIndex.Symbols"/> of all the interfaces of a type that the code base declares.</param>
/// <param name="IsDeclared">A value indicating whether the sources of the project declare the symbol.
/// A symbol that the compiler declares, such as a default constructor or the members of a record, changes when the declaration of its type does.</param>
/// <param name="IsOverridable">A value indicating whether the symbol is virtual, abstract or an override.</param>
public sealed record IndexedSymbol(
    SymbolId Id,
    CodeSymbolKind Kind,
    string Name,
    string MemberName,
    int ContainingType,
    int BaseType,
    ImmutableArray<int> Interfaces,
    bool IsDeclared,
    bool IsOverridable);
