// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAnalysisResultExtensions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;

/// <summary>
/// Gets what the tests assert on out of a result.
/// </summary>
internal static class ImpactAnalysisResultExtensions
{
    /// <summary>
    /// Gets the names of the impacted entry points.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The names of the type and the method of each impacted entry point.</returns>
    public static string[] GetImpacted(this ImpactAnalysisResult result)
    {
        return result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).ToArray();
    }

    /// <summary>
    /// Gets the names of the affected symbols.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The names of the symbols that the changes affect directly.</returns>
    public static string[] GetAffected(this ImpactAnalysisResult result)
    {
        return result.AffectedSymbols.Select(x => x.Symbol.Name).ToArray();
    }

    /// <summary>
    /// Gets the path of the specified impacted entry point.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="entryPointName">The name of the entry point.</param>
    /// <returns>The names of the symbols of the path.</returns>
    public static string[] GetPath(this ImpactAnalysisResult result, string entryPointName)
    {
        return result.ImpactedEntryPoints.Single(x => x.EntryPoint.Name == entryPointName).Path.Select(x => x.Symbol.Name).ToArray();
    }
}
