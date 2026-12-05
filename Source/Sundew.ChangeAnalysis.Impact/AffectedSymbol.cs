// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AffectedSymbol.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// A symbol that is directly affected by a change: a member whose declaration changed, a type whose declaration changed outside of its members,
/// or a project whose project file changed.
/// </summary>
/// <param name="Symbol">The symbol.</param>
/// <param name="Change">The way the change affects the symbol.</param>
/// <param name="FilePath">The path of the changed file.</param>
/// <param name="IsPropagated">A value indicating whether the declaration of the symbol did not change, and the symbol is affected because a member that overrode, hid or implemented it was removed,
/// which may be in another project. The file is then the one of that member.</param>
public sealed record AffectedSymbol(CodeSymbol Symbol, SymbolChangeKind Change, string FilePath, bool IsPropagated = false);
