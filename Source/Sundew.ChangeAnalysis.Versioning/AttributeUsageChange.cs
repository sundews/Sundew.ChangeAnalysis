// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AttributeUsageChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The ways the places where an attribute can be used can change.
/// </summary>
public enum AttributeUsageChange
{
    /// <summary>
    /// The attribute can no longer be used on a kind of target, or no longer more than once.
    /// </summary>
    Narrowed,

    /// <summary>
    /// The attribute can be used on more kinds of targets, or more than once.
    /// </summary>
    Widened,

    /// <summary>
    /// Only whether the attribute is inherited changed.
    /// </summary>
    Other,
}
