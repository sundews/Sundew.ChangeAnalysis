// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DependencyKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// The ways a symbol depends on another symbol.
/// </summary>
public enum DependencyKind : byte
{
    /// <summary>
    /// The symbol references the other symbol in its declaration.
    /// </summary>
    Reference,

    /// <summary>
    /// The symbol is an abstraction that the other symbol implements or overrides, so that using the abstraction may run the other symbol.
    /// </summary>
    Implementation,

    /// <summary>
    /// The symbol is a type or an assembly, and the other symbol is a member of it that runs without being referenced by the code base:
    /// a constructor, a finalizer, a field or property with an initializer, a module initializer or the implementation of an abstraction that is declared elsewhere.
    /// </summary>
    Member,
}
