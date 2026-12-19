// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageComparison.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The result of comparing two versions of a package.
/// </summary>
/// <param name="BasePackage">The version that consumers have, which is the base.</param>
/// <param name="Package">The version that is compared to it.</param>
/// <param name="Findings">The differences with their rules: those of the frameworks and assemblies first, then those of the public API, of the dependencies, and of the other files and the metadata.</param>
/// <param name="Notes">What the comparison could not look at, such as an assembly that could not be read.</param>
public sealed record PackageComparison(Package BasePackage, Package Package, ValueArray<PackageFinding> Findings, ValueArray<string> Notes)
{
    /// <summary>
    /// Gets a value indicating whether the base is the sources of the package as they were, and not a package: <see cref="Sources.SourceBaseComparer"/> compiles them,
    /// and the base package is the package itself with the version of the base, so its frameworks, dependencies and files are not compared.
    /// </summary>
    public bool IsSourceBase { get; init; }

    /// <summary>
    /// Gets a value indicating whether the version of the base is known, so that <see cref="DeclaredLevel"/> means something: a source base whose name has no version has none.
    /// </summary>
    public bool IsBaseVersionKnown { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the public API of the assemblies was compared, which it is not for a package without assemblies, see <see cref="Package.Api"/>.
    /// </summary>
    public bool IsApiCompared { get; init; } = true;

    /// <summary>
    /// Gets why the public API was not compared, when a reason is known, such as why the assemblies of the projects could not be compiled, or <c>null</c>.
    /// </summary>
    public string? ApiNote { get; init; }

    /// <summary>
    /// Gets the package that the public API was compared with, when it is not <see cref="BasePackage"/>, or <c>null</c>.
    /// </summary>
    public Package? ApiBasePackage { get; init; }

    /// <summary>
    /// Gets the level of the differences, which is the highest level among them.
    /// It is <see cref="ChangeLevel.None"/> when nothing that the comparison sees differs: it does not see the bodies of members, which changes in source do.
    /// </summary>
    public ChangeLevel Level => this.Findings.Select(x => x.Level).DefaultIfEmpty(ChangeLevel.None).Max();

    /// <summary>
    /// Gets the level that the version of the package declares against the version of its base.
    /// </summary>
    public ChangeLevel DeclaredLevel => VersionLevels.GetDeclaredLevel(this.BasePackage.Version, this.Package.Version);

    /// <summary>
    /// Gets the contracts of the two versions besides the public API of their assemblies, which the comparison does not see.
    /// </summary>
    public OtherContracts OtherContracts => this.BasePackage.OtherContracts | this.Package.OtherContracts;

    /// <summary>
    /// Gets the level that the version of the package must declare for its changes.
    /// </summary>
    /// <param name="versionsBelowOne">How a version below 1.0 is treated.</param>
    /// <returns>The level.</returns>
    public ChangeLevel GetRequiredLevel(VersionsBelowOne versionsBelowOne = VersionsBelowOne.Shifted)
    {
        return VersionLevels.GetRequiredLevel(this.Level, this.Package.Version, versionsBelowOne);
    }
}
