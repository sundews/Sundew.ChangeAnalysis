// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitEntryPointPlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

[assembly: Sundew.ChangeAnalysis.Impact.Cecil.EntryPointPlugin(
    Sundew.ChangeAnalysis.Impact.TUnit.TUnitEntryPointPlugin.PluginName,
    typeof(Sundew.ChangeAnalysis.Impact.TUnit.TUnitEntryPointPlugin),
    Sundew.ChangeAnalysis.Impact.TUnit.TUnitEntryPointPlugin.FrameworkAssemblyName)]

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Sundew.Base;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// TUnit tests as the entry points of the <c>sia</c> tool, chosen with <c>--entry-points tunit</c> or by TUnit.Core being among the assemblies.
/// Each test is written as its tree node path, which selects it when it is passed to the test application as <c>--treenode-filter</c>.
/// With <c>--entry-points tunit#tests.json</c>, the tests that the test application discovered with <c>--list-tests json</c> are read from the file,
/// and the response file selects each impacted test by its identifier, with every variation of it.
/// </summary>
public sealed class TUnitEntryPointPlugin : IEntryPointPlugin
{
    /// <summary>
    /// The name that chooses TUnit.
    /// </summary>
    public const string PluginName = "tunit";

    /// <summary>
    /// The assembly that every TUnit test project has.
    /// </summary>
    public const string FrameworkAssemblyName = "TUnit.Core";

    private readonly ImmutableArray<TUnitDiscoveredTest>? discoveredTests;

    /// <summary>
    /// Initializes a new instance of the <see cref="TUnitEntryPointPlugin"/> class, which does not know the tests that the test application discovers.
    /// </summary>
    public TUnitEntryPointPlugin()
    {
    }

    private TUnitEntryPointPlugin(ImmutableArray<TUnitDiscoveredTest> discoveredTests)
    {
        this.discoveredTests = discoveredTests;
    }

    /// <summary>
    /// Gets the tests that the test application discovered, or <c>null</c> when they were not given.
    /// </summary>
    public ImmutableArray<TUnitDiscoveredTest>? DiscoveredTests => this.discoveredTests;

    /// <inheritdoc/>
    public IAssemblyEntryPointProvider AssemblyEntryPointProvider { get; } = new TUnitAssemblyEntryPointProvider();

    /// <inheritdoc/>
    public IEntryPointProvider EntryPointProvider { get; } = new TUnitEntryPointProvider();

    /// <inheritdoc/>
    public string GetFilter(EntryPoint entryPoint)
    {
        return entryPoint is TUnitTest test ? test.TreeNodeFilter : entryPoint.Name;
    }

    /// <inheritdoc/>
    public ImmutableArray<string> GetFilters(IReadOnlyList<EntryPoint> entryPoints)
    {
        // A filter selects tests of one class, and a test application takes one filter, so there is a filter for each run of it.
        return TUnitTreeNodeFilter.Create(entryPoints.OfType<TUnitTest>()).Select(x => x.Filter).ToImmutableArray();
    }

    /// <inheritdoc/>
    public string? GetFilterOfAll(string? assemblyName)
    {
        return TUnitTreeNodeFilter.GetFilterOfAll(assemblyName);
    }

    /// <summary>
    /// Creates the plugin for the file of the tests that the test application discovered with <c>--list-tests json</c>.
    /// </summary>
    /// <param name="value">The path of the file.</param>
    /// <returns>The plugin, or what is wrong with the file.</returns>
    public R<IEntryPointPlugin, string> Create(string value)
    {
        if (!TUnitDiscoveredTest.Read(value).TryGet(out var discoveredTests, out var error))
        {
            return R.Error(error);
        }

        IEntryPointPlugin plugin = new TUnitEntryPointPlugin(discoveredTests);
        return R.Success(plugin);
    }

    /// <inheritdoc/>
    public RunOptions? GetRunOptions(IReadOnlyList<EntryPoint>? impactedEntryPoints, IReadOnlyList<EntryPoint> entryPoints)
    {
        return TUnitRunOptions.Get(impactedEntryPoints, entryPoints, this.discoveredTests);
    }
}
