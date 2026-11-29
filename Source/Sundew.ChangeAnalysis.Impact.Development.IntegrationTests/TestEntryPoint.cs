// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestEntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// The entry point of the tests: a method that has the EntryPoint attribute.
/// </summary>
/// <param name="Symbol">The id of the method.</param>
/// <param name="Name">The name of the type and the method.</param>
internal sealed record TestEntryPoint(SymbolId Symbol, string Name) : EntryPoint(Symbol, Name);
