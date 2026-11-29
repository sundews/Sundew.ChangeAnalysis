// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NullabilityChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The ways the nullable annotations of a type or member can change.
/// </summary>
public enum NullabilityChange
{
    /// <summary>
    /// Code that was free of nullable warnings can get one: a value that was accepted may no longer be null, or a value that is given may now be null.
    /// </summary>
    Tightened,

    /// <summary>
    /// No code gets a new nullable warning: null is accepted where it was not, or a value that is given can no longer be null.
    /// </summary>
    Loosened,

    /// <summary>
    /// Nullable annotations were added where there were none.
    /// </summary>
    AnnotationsAdded,
}
