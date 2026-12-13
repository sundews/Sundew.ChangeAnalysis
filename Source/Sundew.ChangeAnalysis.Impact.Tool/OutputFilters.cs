// --------------------------------------------------------------------------------------------------------------------
// <copyright file="OutputFilters.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Linq;
using Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// Makes the filters the tool writes: each filter once, and a filter that selects every entry point alone.
/// </summary>
internal static class OutputFilters
{
    /// <summary>
    /// Gets the filters to run from those of the impacted entry points.
    /// </summary>
    /// <param name="filters">The filters of the impacted entry points.</param>
    /// <param name="entryPointPlugin">The plugin of the entry points.</param>
    /// <param name="assemblyName">The name of the assembly that was built, or <c>null</c> when it is not known.</param>
    /// <returns>The filters, each once in the order they were given, or only the one that selects every entry point when it is among them.</returns>
    public static IReadOnlyList<string> Get(IEnumerable<string> filters, IEntryPointPlugin entryPointPlugin, string? assemblyName)
    {
        // Entry points can share a filter, such as the overloads of a test method, whose tests a filter selects together.
        // An entry point can also stand for all of them, such as a builder of tests that are not found. Its filter makes the others needless, and running them too would run their tests twice.
        var distinctFilters = filters.Distinct(StringComparer.Ordinal).ToList();
        string?[] filtersOfAll = [entryPointPlugin.GetFilterOfAll(assemblyName), entryPointPlugin.GetFilterOfAll(null)];
        var filterOfAll = distinctFilters.FirstOrDefault(x => filtersOfAll.Contains(x, StringComparer.Ordinal));
        return filterOfAll != null ? [filterOfAll] : distinctFilters;
    }
}
