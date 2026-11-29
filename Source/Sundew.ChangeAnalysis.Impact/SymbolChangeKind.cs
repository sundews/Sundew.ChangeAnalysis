// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SymbolChangeKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// The ways a change affects a symbol.
/// </summary>
public enum SymbolChangeKind
{
    /// <summary>
    /// The declaration of the symbol was added.
    /// </summary>
    Added,

    /// <summary>
    /// The declaration of the symbol was modified. For a type that includes that one of its members was removed,
    /// and for a member that an overload of it was removed, which the code that called the overload may now call instead.
    /// </summary>
    Modified,
}
