// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageComparisonOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System.Collections.Generic;

/// <summary>
/// The options of a comparison of packages.
/// </summary>
public sealed record PackageComparisonOptions
{
    /// <summary>
    /// Gets the default options, with which the dependencies of a package are not looked for.
    /// </summary>
    public static PackageComparisonOptions Default { get; } = new();

    /// <summary>
    /// Gets the options of the comparisons of the public API of the assemblies.
    /// </summary>
    public ApiComparisonOptions Api { get; init; } = ApiComparisonOptions.Default;

    /// <summary>
    /// Gets where the dependencies of the base package are looked for, in this order.
    /// The assemblies of a dependency tell the types of the base package that come from it apart, and tell whether its types are in the public API.
    /// A type whose assembly is not found is compared by its name.
    /// </summary>
    public IReadOnlyList<IPackageSource> BaseDependencySources { get; init; } = [];

    /// <summary>
    /// Gets where the dependencies of the package are looked for, in this order.
    /// </summary>
    public IReadOnlyList<IPackageSource> DependencySources { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether a dependency whose types are in the public API and that is raised to a new major version has its two versions compared,
    /// so that it is a major change (MA04) only when its own public API has major changes. Its versions are looked for in the sources of the dependencies.
    /// A major version of a dependency can follow something other than its API, such as the version of .NET for Microsoft.Bcl.AsyncInterfaces.
    /// </summary>
    public bool ComparesDependencyApis { get; init; } = true;
}
