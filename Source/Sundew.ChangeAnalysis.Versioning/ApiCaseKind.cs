// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiCaseKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// What makes a set of cases exhaustive, so that consumers may have code that handles all of them.
/// </summary>
public enum ApiCaseKind
{
    /// <summary>
    /// The cases are the case types of a union type.
    /// </summary>
    Union,

    /// <summary>
    /// The cases are the types that derive from a closed class.
    /// </summary>
    Closed,

    /// <summary>
    /// The cases are the members of an enum or the types that derive from a type, and an attribute marks the enum or type as exhaustive.
    /// </summary>
    Marked,
}
