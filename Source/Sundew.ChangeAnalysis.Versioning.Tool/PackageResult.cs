// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The comparison of a package with its baseline, and the check of its version.
/// </summary>
/// <param name="Comparison">The comparison.</param>
/// <param name="RequiredLevel">The level that the version of the package must declare.</param>
internal sealed record PackageResult(PackageComparison Comparison, ChangeLevel RequiredLevel)
{
    /// <summary>
    /// Gets a value indicating whether the version of the package declares at least the level that its changes need.
    /// A version that has no known base version to declare a level against is not checked, and counts as high enough.
    /// </summary>
    public bool IsVersionHighEnough => !this.Comparison.IsBaseVersionKnown || this.Comparison.DeclaredLevel >= this.RequiredLevel;

    /// <summary>
    /// Gets the lowest version that declares the level that the changes need, as major and minor version for a new major or minor version, the way a project sets it.
    /// </summary>
    public string SuggestedVersion
    {
        get
        {
            var baseVersion = this.Comparison.BasePackage.Version;
            return this.RequiredLevel switch
            {
                ChangeLevel.Major => $"{baseVersion.Major + 1}.0",
                ChangeLevel.Minor => $"{baseVersion.Major}.{baseVersion.Minor + 1}",
                _ => $"{baseVersion.Major}.{baseVersion.Minor}.{baseVersion.Patch + 1}",
            };
        }
    }

    /// <summary>
    /// Describes the contracts of the package besides its API, which the comparison does not see.
    /// </summary>
    /// <returns>The descriptions, none when the package has no such contract.</returns>
    public IReadOnlyList<string> DescribeOtherContracts()
    {
        var descriptions = new List<string>();
        var otherContracts = this.Comparison.OtherContracts;
        if (otherContracts.HasFlag(OtherContracts.CommandLine))
        {
            descriptions.Add("the command line of the tool");
        }

        if (otherContracts.HasFlag(OtherContracts.MSBuild))
        {
            descriptions.Add("the properties, items and targets of its MSBuild files");
        }

        if (otherContracts.HasFlag(OtherContracts.Analyzers))
        {
            descriptions.Add("the diagnostics and the generated code of its analyzers");
        }

        return descriptions;
    }
}
