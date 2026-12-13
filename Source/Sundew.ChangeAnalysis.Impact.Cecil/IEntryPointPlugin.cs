// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IEntryPointPlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Generic;
using System.Collections.Immutable;
using Sundew.Base;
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
    /// Gets the filter that selects the specified entry point when it is run, such as a TUnit tree node path. The tool writes each distinct filter once, and only the filter of <see cref="GetFilterOfAll"/> when an impacted entry point has it.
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
    /// Gets the filter that selects every entry point of the specified assembly, or of all assemblies, in one run.
    /// When a rule says that every entry point is impacted, the tool writes the filter of all assemblies and stops before it loads the assemblies.
    /// Without that filter, it loads them and writes the filter of the assembly that was built, or without that either, the filter of each entry point.
    /// The tool also writes only the filter of all assemblies when an impacted entry point has it as its filter.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly, or <c>null</c> for those of all assemblies.</param>
    /// <returns>The filter, or <c>null</c> when the runner has none, so that the filter of each entry point is written.</returns>
    string? GetFilterOfAll(string? assemblyName) => null;

    /// <summary>
    /// Creates the plugin for the value that follows the name of the plugin and a <c>#</c> in <c>--entry-points</c>, such as the file of the tests that TUnit discovered in <c>tunit#tests.json</c>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The plugin, or what is wrong with the value.</returns>
    R<IEntryPointPlugin, string> Create(string value) => R.Error($"The entry point plugin takes no value, but '{value}' was given.");

    /// <summary>
    /// Gets the options that make the runner run the specified entry points in one run, which the tool writes to the file of <c>--response-file</c>.
    /// The options may select more entry points than those specified, but never fewer, and when none is specified they select none, and the run succeeds.
    /// </summary>
    /// <param name="impactedEntryPoints">The entry points to run, or <c>null</c> for every entry point, also those that only the runner finds.</param>
    /// <param name="entryPoints">Every entry point of the assembly, which is empty when they were not found because every entry point is impacted.</param>
    /// <returns>The options, or <c>null</c> when the runner has no response file.</returns>
    RunOptions? GetRunOptions(IReadOnlyList<EntryPoint>? impactedEntryPoints, IReadOnlyList<EntryPoint> entryPoints) => null;
}
