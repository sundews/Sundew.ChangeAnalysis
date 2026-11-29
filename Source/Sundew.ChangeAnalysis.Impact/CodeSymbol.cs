// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeSymbol.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// Describes a symbol of the code base that takes part in an impact analysis.
/// </summary>
/// <param name="Id">The id of the symbol.</param>
/// <param name="Name">The name of the symbol as it is written in C#, including its namespace, containing types and parameter types.</param>
/// <param name="Kind">The kind of the symbol.</param>
public sealed record CodeSymbol(SymbolId Id, string Name, CodeSymbolKind Kind);
