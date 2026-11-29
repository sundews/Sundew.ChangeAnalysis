// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiVisibility.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// How far a type or member can be used from outside of its assembly.
/// The values are ordered from the least to the most visible.
/// </summary>
public enum ApiVisibility
{
    /// <summary>
    /// Code outside of the assembly cannot use it: it is private, internal or private protected, or it is a protected member of a type that cannot be derived from outside of the assembly.
    /// </summary>
    NotVisible,

    /// <summary>
    /// Types outside of the assembly that derive from its type can use it.
    /// </summary>
    Protected,

    /// <summary>
    /// All code outside of the assembly can use it.
    /// </summary>
    Public,
}
