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
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// TUnit tests as the entry points of the <c>sia</c> tool, chosen with <c>--entry-points tunit</c> or by TUnit.Core being among the assemblies.
/// Each test is written as its tree node path, which selects it when it is passed to the test application as <c>--treenode-filter</c>.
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
}
