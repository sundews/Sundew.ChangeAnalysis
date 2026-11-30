// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceBaseOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System.Collections.Generic;
using NuGet.Versioning;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// The options of comparing a package with its sources as they were at the base.
/// </summary>
/// <param name="RepositoryPath">The root directory of the repository that the changes are in and that the package was built from.</param>
public sealed record SourceBaseOptions(string RepositoryPath)
{
    /// <summary>
    /// Gets the directories that the build wrote other paths for in the debug information of the assemblies,
    /// or <c>null</c> for the repository written as <c>/_/</c>, which is what a build on a build server writes.
    /// </summary>
    public IReadOnlyList<SourceRoot>? SourceRoots { get; init; }

    /// <summary>
    /// Gets the version that the package had at the base, such as the one in the name of the tag of a release, or <c>null</c> when it is not known.
    /// </summary>
    public NuGetVersion? BaseVersion { get; init; }

    /// <summary>
    /// Gets the commit of the base, or <c>null</c> when it is not known.
    /// </summary>
    public string? BaseCommit { get; init; }

    /// <summary>
    /// Gets the options of the comparisons of the public API of the assemblies.
    /// </summary>
    public ApiComparisonOptions Api { get; init; } = ApiComparisonOptions.Default;

    /// <summary>
    /// Gets other directories in which the assemblies that the assemblies were compiled against are looked for, besides those that <see cref="ReferenceResolver.ForProject"/> looks in.
    /// </summary>
    public IReadOnlyList<string> ReferenceDirectories { get; init; } = [];
}
