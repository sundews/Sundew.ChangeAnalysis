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
    /// Gets the debug information of the assemblies in the <c>lib</c> folder, the ones the package runs with, ordered by their paths:
    /// from the <c>.pdb</c> files of the package, from the symbol package (<c>.snupkg</c>) beside a <c>.nupkg</c> file, or from the assemblies themselves when it is embedded in them.
    /// An assembly without debug information is not among them.
    /// </summary>
    public ValueArray<PackageDebugInformation> DebugInformation { get; init; } = ValueArray<PackageDebugInformation>.Empty;

    /// <summary>
    /// Gets a value indicating whether the package was made from the evaluation of its project, before a build, and not read from a package that a build packed: <see cref="Projects.ProjectPackages"/> makes them.
    /// Its frameworks have no assemblies, unless they were compiled from its projects, see <see cref="Api"/>.
    /// </summary>
    public bool IsFromProject { get; init; }

    /// <summary>
    /// Gets where the assemblies of the package come from, which tells whether its public API can be compared: from a package by default.
    /// </summary>
    public PackageApi Api { get; init; } = new PackageApi.Assemblies();

    /// <summary>
    /// Gives the id and the version of the package.
    /// </summary>
    /// <returns>The id and the version.</returns>
    public override string ToString()
    {
        return $"{this.Id} {this.Version.ToNormalizedString()}";
    }
}
