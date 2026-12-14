// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceComparison.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System;
using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The changes of the sources of a repository, related to the packages that ship them.
/// </summary>
/// <param name="Packages">The changes of each package, in the order the packages were given.</param>
/// <param name="UnshippedFiles">The changed files that no package ships and that no shipped project builds with, such as tests (NO02), relative to the root of the repository.</param>
/// <param name="UnanalyzedFiles">The changed paths of what shipped assemblies are built from whose effect is not analyzed (PA11), such as a file that a project embeds or a submodule, relative to the root of the repository.</param>
/// <param name="Notes">What the comparison could not look at for the repository as a whole, such as a build file that several projects share.</param>
public sealed record SourceComparison(ValueArray<PackageSourceChanges> Packages, ValueArray<string> UnshippedFiles, ValueArray<string> UnanalyzedFiles, ValueArray<string> Notes)
{
    /// <summary>
    /// Gets the changes of the specified package.
    /// </summary>
    /// <param name="packageId">The id of the package.</param>
    /// <returns>The changes, or <c>null</c> when the package was not compared.</returns>
    public PackageSourceChanges? GetPackage(string packageId)
    {
        return this.Packages.FirstOrDefault(x => string.Equals(x.PackageId, packageId, StringComparison.OrdinalIgnoreCase));
    }
}
