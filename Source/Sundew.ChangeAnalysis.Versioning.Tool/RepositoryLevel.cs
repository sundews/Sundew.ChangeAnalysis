// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RepositoryLevel.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.Linq;
using NuGet.Versioning;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The level of the changes of the packages that are compared together, and the bump that their shared version needs.
/// </summary>
/// <param name="Level">The highest level of the packages.</param>
/// <param name="Bump">The highest bump that the packages need.</param>
/// <param name="Added">The packages that were added to those that were released before, which are a minor change (MI21).</param>
/// <param name="Removed">The packages that were released before and are not packed anymore, which are a major change (MA51).</param>
internal sealed record RepositoryLevel(ChangeLevel Level, ChangeLevel Bump, IReadOnlyList<Package> Added, IReadOnlyList<RemovedPackage> Removed)
{
    /// <summary>
    /// Gets the level that the versions of the projects declare, which the bump is at least, or <see cref="ChangeLevel.None"/> when it plays no part.
    /// </summary>
    public ChangeLevel DeclaredLevel { get; init; }

    /// <summary>
    /// Gets a value indicating whether the declared level is higher than the bump that the changes need, so that it is what raised the bump.
    /// </summary>
    public bool IsRaisedByDeclaredLevel { get; init; }

    /// <summary>
    /// Gets the level of the compared packages, with a package that was added to them, which is a minor change (MI21), and one that was removed from them, which is a major change (MA51),
    /// or <c>null</c> when no package was compared and none was removed.
    /// </summary>
    /// <param name="results">The packages that were compared with their baseline.</param>
    /// <param name="added">The packages that have no package in the baseline and are known to be new, not just missing from a baseline that was given.</param>
    /// <param name="removed">The packages that were released before and are not packed anymore.</param>
    /// <param name="versionsBelowOne">What a version below 1.0 needs.</param>
    /// <param name="declaredLevel">The level that the versions of the projects declare, which the bump is at least, or <see cref="ChangeLevel.None"/>.</param>
    /// <returns>The level, or <c>null</c>.</returns>
    public static RepositoryLevel? Get(IReadOnlyList<PackageResult> results, IReadOnlyList<Package> added, IReadOnlyList<RemovedPackage> removed, VersionsBelowOne versionsBelowOne, ChangeLevel declaredLevel = ChangeLevel.None)
    {
        // When every package is new, the release is a first one and has no level. A package that is added to released ones is shipped with their next version, which tells consumers that there is more,
        // and the consumers of one that is removed get no new version of it.
        if (results.Count == 0 && removed.Count == 0)
        {
            return null;
        }

        var level = results.Select(x => x.Comparison.Level).DefaultIfEmpty(ChangeLevel.None).Max();
        var bump = results.Select(x => x.RequiredLevel).DefaultIfEmpty(ChangeLevel.None).Max();
        foreach (var package in added)
        {
            level = Max(level, VersioningRules.PackageAdded.Level);
            bump = Max(bump, VersionLevels.GetRequiredLevel(VersioningRules.PackageAdded.Level, package.Version, versionsBelowOne));
        }

        foreach (var package in removed)
        {
            level = Max(level, VersioningRules.PackageRemoved.Level);
            bump = Max(bump, VersionLevels.GetRequiredLevel(VersioningRules.PackageRemoved.Level, package.Version, versionsBelowOne));
        }

        // A version that the projects declare is a floor of the bump, so that a hand-edited major version is what the release gets.
        return new RepositoryLevel(level, Max(bump, declaredLevel), added, removed) { DeclaredLevel = declaredLevel, IsRaisedByDeclaredLevel = declaredLevel > bump };
    }

    /// <summary>
    /// Gets the version that the shared version of the packages becomes: the version of the base raised by the bump.
    /// </summary>
    /// <param name="baseVersion">The version of the base, or <c>null</c> when it is not known.</param>
    /// <returns>The version, or <c>null</c> when the version of the base is not known or the changes need no bump.</returns>
    public NuGetVersion? GetNextVersion(NuGetVersion? baseVersion)
    {
        return baseVersion == null
            ? null
            : this.Bump switch
            {
                ChangeLevel.Major => new NuGetVersion(baseVersion.Major + 1, 0, 0),
                ChangeLevel.Minor => new NuGetVersion(baseVersion.Major, baseVersion.Minor + 1, 0),
                ChangeLevel.Patch => new NuGetVersion(baseVersion.Major, baseVersion.Minor, baseVersion.Patch + 1),
                _ => null,
            };
    }

    /// <summary>
    /// Gets a value indicating whether a package is one that was added, which is a minor change (MI21).
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><c>true</c> when it was added.</returns>
    public bool IsAdded(Package package)
    {
        return this.Added.Contains(package);
    }

    private static ChangeLevel Max(ChangeLevel first, ChangeLevel second)
    {
        return first.CompareTo(second) >= 0 ? first : second;
    }
}
