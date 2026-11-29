// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeSymbolKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// The kinds of symbols an impact analysis works with.
/// </summary>
public enum CodeSymbolKind
{
    /// <summary>
    /// An assembly, which stands for a project as a whole.
    /// </summary>
    Assembly,

    /// <summary>
    /// A class, struct, record, interface, enum or delegate.
    /// </summary>
    Type,

    /// <summary>
    /// A method, constructor, finalizer or operator.
    /// </summary>
    Method,

    /// <summary>
    /// A property or an indexer.
    /// </summary>
    Property,

    /// <summary>
    /// A field, constant or enum member.
    /// </summary>
    Field,

    /// <summary>
    /// An event.
    /// </summary>
    Event,
}
