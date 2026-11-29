// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiTypeKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The kinds of types that consumers tell apart.
/// </summary>
public enum ApiTypeKind
{
    /// <summary>
    /// A class that is not a record.
    /// </summary>
    Class,

    /// <summary>
    /// A record class.
    /// </summary>
    Record,

    /// <summary>
    /// A struct, which includes a record struct: an assembly does not tell that a struct is a record.
    /// </summary>
    Struct,

    /// <summary>
    /// A ref struct.
    /// </summary>
    RefStruct,

    /// <summary>
    /// An interface.
    /// </summary>
    Interface,

    /// <summary>
    /// An enum.
    /// </summary>
    Enum,

    /// <summary>
    /// A delegate.
    /// </summary>
    Delegate,

    /// <summary>
    /// A union type.
    /// </summary>
    Union,
}
