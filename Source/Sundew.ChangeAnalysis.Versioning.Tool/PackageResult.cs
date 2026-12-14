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
/// The comparison of a package with its baseline, and the bump of the version that its changes need.
/// </summary>
/// <param name="Comparison">The comparison.</param>
/// <param name="RequiredLevel">The bump of the version that the changes need, which is one level less than their level below 1.0 unless versions below 1.0 are strict.</param>
internal sealed record PackageResult(PackageComparison Comparison, ChangeLevel RequiredLevel)
{
    /// <summary>
    /// Gets the declarations whose changes the sources tell, for a package that was made from its project, whose public API was not compared: what the build may find to change the API.
    /// </summary>
    public IReadOnlyList<string> ChangedDeclarations { get; init; } = [];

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
