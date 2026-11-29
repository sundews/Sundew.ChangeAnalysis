// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IPackageSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Versioning;

/// <summary>
/// Finds the packages that a package depends on, so that the types of their assemblies are known when the package is compared.
/// </summary>
public interface IPackageSource
{
    /// <summary>
    /// Finds a package.
    /// </summary>
    /// <param name="id">The id of the package.</param>
    /// <param name="versionRange">The versions that are accepted.</param>
    /// <returns>The package with the version that a restore would choose among those of the source, or <c>null</c> when the source has none.</returns>
    Package? Find(string id, VersionRange versionRange);
}
