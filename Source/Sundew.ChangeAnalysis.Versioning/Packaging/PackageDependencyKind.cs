// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageDependencyKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The kinds of dependency of a package.
/// </summary>
public enum PackageDependencyKind
{
    /// <summary>
    /// A package that code which references this one also compiles against.
    /// </summary>
    Package,

    /// <summary>
    /// A package whose compile assets are excluded, such as an analyzer or a package that only takes part in the build.
    /// </summary>
    BuildOnly,

    /// <summary>
    /// A shared framework that the package needs, such as <c>Microsoft.AspNetCore.App</c>.
    /// </summary>
    FrameworkReference,
}
