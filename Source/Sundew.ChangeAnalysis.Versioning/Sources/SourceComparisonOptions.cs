// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceComparisonOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// The options of comparing the changes of sources.
/// </summary>
/// <param name="RepositoryPath">The root directory of the repository that the changes are in and that the packages were built from.</param>
public sealed record SourceComparisonOptions(string RepositoryPath)
{
    /// <summary>
    /// Gets the directories that the build wrote other paths for in the debug information of the assemblies,
    /// or <c>null</c> for the repository written as <c>/_/</c>, which is what a build on a build server writes.
    /// </summary>
    public IReadOnlyList<SourceRoot>? SourceRoots { get; init; }

    /// <summary>
    /// Gets a value indicating whether the packages are compared with packages of the base, which show what a project file changes in their frameworks, dependencies and files.
    /// It is <c>false</c> when they are compared with their sources at the base, see <see cref="SourceBaseComparer"/>.
    /// </summary>
    public bool ComparesPackages { get; init; } = true;
}
