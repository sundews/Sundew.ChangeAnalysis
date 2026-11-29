// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiVirtuality.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// Whether and how a member takes part in overriding.
/// </summary>
public enum ApiVirtuality
{
    /// <summary>
    /// The member is not virtual.
    /// </summary>
    None,

    /// <summary>
    /// The member is virtual and has an implementation.
    /// </summary>
    Virtual,

    /// <summary>
    /// The member is abstract.
    /// </summary>
    Abstract,

    /// <summary>
    /// The member overrides a member of a base type and can be overridden itself.
    /// </summary>
    Override,

    /// <summary>
    /// The member overrides a member of a base type and cannot be overridden.
    /// </summary>
    SealedOverride,
}
