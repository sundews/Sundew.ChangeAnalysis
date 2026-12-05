// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IEntryPointPlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Generic;
using System.Collections.Immutable;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Interface for implementing a kind of entry point of the <c>sia</c> tool, such as the tests of a test framework, which an assembly declares with <see cref="EntryPointPluginAttribute"/>.
/// It pairs the provider that finds the entry points in the assemblies with the one that creates them from an index, and says how each entry point is run.
/// </summary>
public interface IEntryPointPlugin
{
    /// <summary>
    /// Gets the provider that finds the entry points in the assemblies.
    /// </summary>
    IAssemblyEntryPointProvider AssemblyEntryPointProvider { get; }

    /// <summary>
    /// Gets the provider that creates the entry points from the index of the assemblies. Its <see cref="IEntryPointProvider.Kind"/> is that of <see cref="AssemblyEntryPointProvider"/>.
    /// </summary>
    IEntryPointProvider EntryPointProvider { get; }

    /// <summary>
    /// Gets the filter that selects the specified entry point when it is run, such as a TUnit tree node path. It is a line of the output of the tool.
    /// </summary>
    /// <param name="entryPoint">An entry point that <see cref="EntryPointProvider"/> created.</param>
    /// <returns>The filter.</returns>
    string GetFilter(EntryPoint entryPoint);

    /// <summary>
    /// Gets the filters that together select exactly the specified entry points, each for one run, as few as the runner allows.
    /// </summary>
    /// <param name="entryPoints">Entry points that <see cref="EntryPointProvider"/> created.</param>
    /// <returns>The filters.</returns>
    ImmutableArray<string> GetFilters(IReadOnlyList<EntryPoint> entryPoints);

    /// <summary>
    /// Gets the filter that selects every entry point of the specified assembly in one run, which is what the tool writes when a rule says that every entry point is impacted.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly, or <c>null</c> for those of all assemblies.</param>
    /// <returns>The filter, or <c>null</c> when the runner has none, so that the filter of each entry point is written.</returns>
    string? GetFilterOfAll(string? assemblyName) => null;
}
