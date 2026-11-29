// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// A place where execution of the code base starts, and which an impact analysis reports when a change can reach it.
/// A test is the typical entry point. An <see cref="IEntryPointProvider"/> derives its own kind of entry point from this record.
/// </summary>
/// <param name="Symbol">The id of the symbol that is the entry point, such as the test method.</param>
/// <param name="Name">The name that presents the entry point.</param>
public abstract record EntryPoint(SymbolId Symbol, string Name);
