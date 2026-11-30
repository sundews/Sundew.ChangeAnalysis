// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BaseKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

/// <summary>
/// What the packages of the build are compared with.
/// </summary>
internal enum BaseKind
{
    /// <summary>
    /// The packages of the release that the base of the changes is the tag of, found by the version in its name.
    /// </summary>
    Release,

    /// <summary>
    /// The sources of the packages as they were at the base of the changes, compiled from what the debug information of the build records.
    /// </summary>
    Sources,
}
