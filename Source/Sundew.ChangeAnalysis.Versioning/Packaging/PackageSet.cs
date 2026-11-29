// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageSet.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using System.Linq;
using NuGet.Versioning;

/// <summary>
/// Packages that were read, such as the other packages that a repository builds, as a source of dependencies.
/// </summary>
public sealed class PackageSet : IPackageSource
{
    private readonly Dictionary<string, Package[]> packages;

    /// <summary>
    /// Initializes a new instance of the <see cref="PackageSet"/> class.
    /// </summary>
    /// <param name="packages">The packages.</param>
    public PackageSet(IEnumerable<Package> packages)
    {
        this.packages = packages.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public Package? Find(string id, VersionRange versionRange)
    {
        if (!this.packages.TryGetValue(id, out var candidates))
        {
            return null;
        }

        var version = versionRange.FindBestMatch(candidates.Select(x => x.Version));
        return version == null ? null : candidates.First(x => x.Version == version);
    }
}
