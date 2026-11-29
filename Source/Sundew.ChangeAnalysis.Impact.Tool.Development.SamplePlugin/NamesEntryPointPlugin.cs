// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NamesEntryPointPlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

[assembly: Sundew.ChangeAnalysis.Impact.Cecil.EntryPointPlugin(
    Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin.NamesEntryPointPlugin.PluginName,
    typeof(Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin.NamesEntryPointPlugin),
    Sundew.ChangeAnalysis.Impact.TUnit.TUnitEntryPointPlugin.FrameworkAssemblyName)]

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.TUnit;

/// <summary>
/// TUnit tests written as their full names. It applies to the same assemblies as the TUnit plugin of the tool, so the two have to be told apart.
/// </summary>
public sealed class NamesEntryPointPlugin : IEntryPointPlugin
{
    public const string PluginName = "names";

    private readonly TUnitEntryPointPlugin testPlugin = new();

    public NamesEntryPointPlugin()
    {
        CreationLog.Write(nameof(NamesEntryPointPlugin));
    }

    public IAssemblyEntryPointProvider AssemblyEntryPointProvider => this.testPlugin.AssemblyEntryPointProvider;

    public IEntryPointProvider EntryPointProvider => this.testPlugin.EntryPointProvider;

    public string GetFilter(EntryPoint entryPoint)
    {
        return entryPoint.Name;
    }

    public ImmutableArray<string> GetFilters(IReadOnlyList<EntryPoint> entryPoints)
    {
        return entryPoints.Select(x => x.Name).ToImmutableArray();
    }
}
