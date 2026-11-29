// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Package.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Versioning;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// A NuGet package as far as its version is concerned: what code compiles against, what it depends on, and its other files.
/// </summary>
/// <param name="Id">The id of the package.</param>
/// <param name="Version">The version of the package.</param>
/// <param name="RepositoryCommit">The commit that the package was built from, as its manifest names it, or <c>null</c>.</param>
/// <param name="Frameworks">The target frameworks and their assemblies, ordered by their short names.</param>
/// <param name="DependencyGroups">The dependencies for each framework.</param>
/// <param name="Metadata">The metadata of the manifest other than the id, the version, the dependencies and the commit.</param>
/// <param name="Files">The other files of the package, ordered by their paths.</param>
/// <param name="OtherContracts">The contracts that the package has besides the public API of its assemblies.</param>
/// <param name="Source">The file or folder that the package was read from.</param>
public sealed record Package(
    string Id,
    NuGetVersion Version,
    string? RepositoryCommit,
    ValueArray<PackageFramework> Frameworks,
    ValueArray<PackageDependencyGroup> DependencyGroups,
    ValueArray<PackageMetadataValue> Metadata,
    ValueArray<PackedFile> Files,
    OtherContracts OtherContracts,
    string Source)
{
    /// <summary>
    /// Gives the id and the version of the package.
    /// </summary>
    /// <returns>The id and the version.</returns>
    public override string ToString()
    {
        return $"{this.Id} {this.Version.ToNormalizedString()}";
    }
}
