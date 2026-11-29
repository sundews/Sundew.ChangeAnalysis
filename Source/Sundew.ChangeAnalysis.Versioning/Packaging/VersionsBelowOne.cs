// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersionsBelowOne.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// How the level that changes need is found for a version below 1.0, for which Semantic Versioning allows anything.
/// </summary>
public enum VersionsBelowOne
{
    /// <summary>
    /// One level less is needed: a major change needs a new minor version, and a minor change a new patch version.
    /// </summary>
    Shifted,

    /// <summary>
    /// The same level is needed as from 1.0.
    /// </summary>
    Strict,
}
