// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiModifier.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The modifiers of a type or member that can be added or removed without the type or member becoming another one.
/// </summary>
public enum ApiModifier
{
    /// <summary>
    /// The static modifier.
    /// </summary>
    Static,

    /// <summary>
    /// The sealed modifier of a class.
    /// </summary>
    Sealed,

    /// <summary>
    /// The abstract modifier of a class.
    /// </summary>
    Abstract,

    /// <summary>
    /// The readonly modifier of a struct or of a member of a struct.
    /// </summary>
    ReadOnly,

    /// <summary>
    /// The required modifier of a property or field.
    /// </summary>
    Required,

    /// <summary>
    /// The closed modifier of a class.
    /// </summary>
    Closed,
}
