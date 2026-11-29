// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EntryPointPlugins.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sundew.Base;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// The entry point plugins of the impact tool, which find the tests: the part of the plugin catalog that only this tool has.
/// </summary>
internal static class EntryPointPlugins
{
    private const string EntryPointsOption = "--entry-points";

    /// <summary>
    /// Gets the kind of the entry point plugins.
    /// </summary>
    public static PluginKind Kind { get; } = new(typeof(EntryPointPluginAttribute).FullName!);

    /// <summary>
    /// Creates the entry point plugin of the specified name, or, without a name, the one that applies to the specified directory.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="name">The name that was given with <c>--entry-points</c>, or <c>null</c>.</param>
    /// <param name="assemblyDirectory">The directory of the assemblies that are analyzed.</param>
    /// <returns>The plugin, or why there is none.</returns>
    public static R<IEntryPointPlugin, string> GetEntryPoints(this PluginCatalog catalog, string? name, string assemblyDirectory)
    {
        var entryPoints = catalog.GetPlugins(Kind).ToArray();
        if (name != null)
        {
            var matches = entryPoints.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            return matches switch
            {
                [] => R.Error($"No entry point plugin is called '{name}'. The entry point plugins are: {PluginCatalog.Describe(entryPoints)}."),
                [var match] => PluginCatalog.Create<IEntryPointPlugin>(match),
                _ => R.Error($"More than one plugin is the entry point plugin '{name}': {string.Join(", ", matches.Select(x => x.Origin))}."),
            };
        }

        // Each line of the output is a filter of the runner of one kind of entry point, so exactly one plugin is used.
        var applicable = entryPoints.Where(x => File.Exists(Path.Combine(assemblyDirectory, x.FrameworkAssemblyName + PluginCatalog.AssemblyExtension))).ToArray();
        return applicable switch
        {
            [] => R.Error($"No entry point plugin applies to '{assemblyDirectory}'. The entry point plugins are: {DescribeFrameworks(entryPoints)}. Choose one with {EntryPointsOption}."),
            [var match] => PluginCatalog.Create<IEntryPointPlugin>(match),
            _ => R.Error($"More than one entry point plugin applies to '{assemblyDirectory}': {PluginCatalog.Describe(applicable)}. Choose one with {EntryPointsOption}."),
        };
    }

    private static string DescribeFrameworks(IEnumerable<PluginReference> plugins)
    {
        return string.Join(", ", plugins.Select(x => $"{x.Name}, which applies with {x.FrameworkAssemblyName}{PluginCatalog.AssemblyExtension}"));
    }
}
