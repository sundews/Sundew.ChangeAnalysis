// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DefaultValueChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The ways the default value of a parameter can change.
/// </summary>
public enum DefaultValueChange
{
    /// <summary>
    /// The parameter got a default value.
    /// </summary>
    Added,

    /// <summary>
    /// The parameter lost its default value.
    /// </summary>
    Removed,

    /// <summary>
    /// The default value of the parameter is another one.
    /// </summary>
    Changed,
}
