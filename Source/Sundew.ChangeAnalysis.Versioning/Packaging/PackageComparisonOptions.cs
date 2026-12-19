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
    /// Gets a value indicating whether the public API of the assemblies is compared. It is not compared for packages without assemblies, such as packages that were made from the evaluation of their projects
    /// without compiling them, see <see cref="Package.Api"/>: whether the types of a dependency are in the public API is then not known either.
    /// </summary>
    public bool ComparesApi { get; init; } = true;

    /// <summary>
    /// Gets the package whose public API the package is compared with, or <c>null</c> for the base package itself.
    /// A package that was compiled from its projects before a build is compared with its project at the base for its frameworks, dependencies and files, and with the package of the release for its public API.
    /// </summary>
    public Package? ApiBase { get; init; }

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

    /// <summary>
    /// Gets the ids of the packages that are compared together and share their version, such as the packages of a repository.
    /// A dependency on one of them that goes from the version of the base to that of the package within the same major version changes with the version alone, and is no change (NO03).
    /// </summary>
    public IReadOnlySet<string> SharedVersionPackageIds { get; init; } = new HashSet<string>();

    /// <summary>
    /// Gets the names of the assemblies of a .NET tool whose sources are compared as well, such as by <see cref="Sources.SourceComparer"/>, which tells them in <see cref="Sources.PackageSourceChanges.ToolAssembliesWithSources"/>.
    /// They, their debug information and their satellite assemblies are not compared as files, because they differ in every build and the changes of their sources tell what changed.
    /// Other assemblies of a tool are compared by their content, so without the changes of the sources every build of a tool is a patch change (PA07).
    /// </summary>
    public IReadOnlySet<string> ToolAssembliesWithComparedSources { get; init; } = new HashSet<string>();
}
