// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EntryPointDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.EntryPoints;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

/// <summary>
/// An entry point as an <see cref="IEntryPointProvider"/> found it in a project, together with the symbols that decide whether it is impacted.
/// </summary>
/// <param name="EntryPoint">The entry point.</param>
/// <param name="Symbol">The symbol that is the entry point, such as the test method. The entry point is impacted when this symbol is.</param>
/// <param name="Dependencies">The symbols the entry point depends on without referencing them in code, because the framework that runs it uses them on its behalf,
/// such as the class a test framework creates to run a test and the methods it calls before and after the test. The entry point is impacted when one of them is.</param>
public sealed record EntryPointDeclaration(EntryPoint EntryPoint, ISymbol Symbol, ImmutableArray<ISymbol> Dependencies);
