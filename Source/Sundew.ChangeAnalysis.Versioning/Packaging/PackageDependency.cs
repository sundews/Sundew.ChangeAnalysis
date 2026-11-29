// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageDependency.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Versioning;

/// <summary>
/// A dependency of a package.
/// </summary>
/// <param name="Id">The id of the package, or the name of the shared framework.</param>
/// <param name="VersionRange">The versions that the dependency accepts, which is any version when the package does not say; <c>null</c> for a shared framework.</param>
/// <param name="Kind">The kind of dependency.</param>
public sealed record PackageDependency(string Id, VersionRange? VersionRange, PackageDependencyKind Kind)
{
    /// <summary>
    /// Gets the versions as the package wrote them.
    /// </summary>
    public string Versions => this.VersionRange == null ? string.Empty : this.VersionRange.OriginalString ?? this.VersionRange.ToNormalizedString();

    /// <summary>
    /// Describes the dependency for a message.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString()
    {
        return this.Kind == PackageDependencyKind.FrameworkReference ? $"the framework reference '{this.Id}'" : $"the dependency on {this.Id} {this.Versions}".TrimEnd();
    }
}
