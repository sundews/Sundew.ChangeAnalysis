// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DependencyChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// How a dependency that both versions of a package have changed.
/// </summary>
public enum DependencyChange
{
    /// <summary>
    /// The lowest version it accepts is of a higher major version.
    /// </summary>
    RaisedToNewMajor,

    /// <summary>
    /// The lowest version it accepts is higher and of the same major version.
    /// </summary>
    RaisedWithinMajor,

    /// <summary>
    /// The lowest version it accepts is lower.
    /// </summary>
    Lowered,

    /// <summary>
    /// The lowest version it accepts is the same, and the range of versions is not, such as when a highest version is added.
    /// </summary>
    RangeChanged,

    /// <summary>
    /// The versions of a dependency that is only used by the build changed.
    /// </summary>
    BuildOnlyChanged,

    /// <summary>
    /// The dependency is no longer compiled against: its compile assets are excluded.
    /// </summary>
    MadeBuildOnly,

    /// <summary>
    /// The dependency was only used by the build and is now compiled against.
    /// </summary>
    MadeCompiledAgainst,

    /// <summary>
    /// The dependency is a package of the same repository that shares the version of the package, and its lowest version went from the version of the base to that of the package with it, within the same major version.
    /// </summary>
    RaisedWithPackage,
}
