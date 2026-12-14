// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RemovedPackage.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using NuGet.Versioning;

/// <summary>
/// A package that the base packed and that is not packed anymore, which is a major change (MA51): consumers of it get no new version.
/// </summary>
/// <param name="Id">The id of the package.</param>
/// <param name="Version">The version of the package at the base.</param>
/// <param name="Reason">Why it is not packed anymore, such as that its project was deleted.</param>
internal sealed record RemovedPackage(string Id, NuGetVersion Version, string Reason)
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
