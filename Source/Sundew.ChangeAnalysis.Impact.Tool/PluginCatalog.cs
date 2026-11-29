// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginCatalog.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Sundew.Base;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.TUnit;
using Sundew.ChangeAnalysis.Plugins;
using Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// The plugins that the tool can use: those that are part of it, and those of the assemblies that were given with <c>--plugins</c>, which are the only ones that are loaded.
/// An assembly is not loaded until one of its plugins is chosen, so no code of a plugin that is not used runs.
/// </summary>
internal sealed class PluginCatalog
{
    private const string BuiltIn = "the tool";
    private const string AssemblyExtension = ".dll";
    private const string EntryPointsOption = "--entry-points";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly ImmutableArray<PluginReference> changeSources;
    private readonly ImmutableArray<PluginReference> entryPoints;

    private PluginCatalog(ImmutableArray<PluginReference> changeSources, ImmutableArray<PluginReference> entryPoints)
    {
        this.changeSources = changeSources;
        this.entryPoints = entryPoints;
    }

    /// <summary>
    /// Creates the catalog of the plugins of the tool and of the specified paths.
    /// </summary>
    /// <param name="pluginPaths">The paths of plugin assemblies, and of directories whose assemblies are read, but not those of their subdirectories.</param>
    /// <returns>The catalog, or what is wrong with a path.</returns>
    public static R<PluginCatalog, string> Create(IEnumerable<string> pluginPaths)
    {
        var plugins = new List<PluginReference>();

        // The plugins that are part of the tool are declared the same way as the others.
        foreach (var assembly in new[] { typeof(GitChangeSourcePlugin).Assembly, typeof(TUnitEntryPointPlugin).Assembly }.Distinct())
        {
            plugins.AddRange(assembly.GetCustomAttributes<ChangeSourcePluginAttribute>().Select(x => new PluginReference(PluginKind.ChangeSource, x.Scheme, BuiltIn, null, CreateBuiltIn(x.PluginType))));
            plugins.AddRange(assembly.GetCustomAttributes<EntryPointPluginAttribute>().Select(x => new PluginReference(PluginKind.EntryPoint, x.Name, BuiltIn, x.FrameworkAssemblyName, CreateBuiltIn(x.PluginType))));
        }

        var loadedAssemblies = new Dictionary<string, Assembly>(PathComparer);
        var readPaths = new HashSet<string>(PathComparer);
        foreach (var pluginPath in pluginPaths)
        {
            var fullPath = Path.GetFullPath(pluginPath);
            if (File.Exists(fullPath))
            {
                if (!readPaths.Add(fullPath))
                {
                    continue;
                }

                if (IsToolAssembly(fullPath))
                {
                    return R.Error($"'{pluginPath}' is an assembly of the tool, whose plugins are always available.");
                }

                var declarations = PluginMetadataReader.Read(fullPath);
                if (declarations.IsEmpty)
                {
                    return R.Error($"'{pluginPath}' declares no plugin.");
                }

                plugins.AddRange(declarations.Select(x => CreateReference(fullPath, x, loadedAssemblies)));
            }
            else if (Directory.Exists(fullPath))
            {
                // A plugin is built with copies of the assemblies of the tool that it references, but it is given the tool's, so their plugins are the tool's too.
                foreach (var filePath in Directory.GetFiles(fullPath, "*" + AssemblyExtension).Order(StringComparer.Ordinal).Where(x => !IsToolAssembly(x) && readPaths.Add(x)))
                {
                    plugins.AddRange(PluginMetadataReader.Read(filePath).Select(x => CreateReference(filePath, x, loadedAssemblies)));
                }
            }
            else
            {
                return R.Error($"The plugin path '{pluginPath}' does not exist.");
            }
        }

        return R.Success(new PluginCatalog(
            plugins.Where(x => x.Kind == PluginKind.ChangeSource).ToImmutableArray(),
            plugins.Where(x => x.Kind == PluginKind.EntryPoint).ToImmutableArray()));
    }

    /// <summary>
    /// Creates the change source plugin of the specified scheme.
    /// </summary>
    /// <param name="scheme">The scheme, which is what comes before the <c>#</c> of <c>--since</c>.</param>
    /// <returns>The plugin, or why there is none.</returns>
    public R<IChangeSourcePlugin, string> GetChangeSource(string scheme)
    {
        var matches = this.changeSources.Where(x => string.Equals(x.Name, scheme, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches switch
        {
            [] => R.Error($"No change source is called '{scheme}'. The change sources are: {Describe(this.changeSources)}."),
            [var match] => Create<IChangeSourcePlugin>(match),
            _ => R.Error($"More than one plugin is the change source '{scheme}': {string.Join(", ", matches.Select(x => x.Origin))}."),
        };
    }

    /// <summary>
    /// Creates the entry point plugin of the specified name, or, without a name, the one that applies to the specified directory.
    /// </summary>
    /// <param name="name">The name that was given with <c>--entry-points</c>, or <c>null</c>.</param>
    /// <param name="assemblyDirectory">The directory of the assemblies that are analyzed.</param>
    /// <returns>The plugin, or why there is none.</returns>
    public R<IEntryPointPlugin, string> GetEntryPoints(string? name, string assemblyDirectory)
    {
        if (name != null)
        {
            var matches = this.entryPoints.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            return matches switch
            {
                [] => R.Error($"No entry point plugin is called '{name}'. The entry point plugins are: {Describe(this.entryPoints)}."),
                [var match] => Create<IEntryPointPlugin>(match),
                _ => R.Error($"More than one plugin is the entry point plugin '{name}': {string.Join(", ", matches.Select(x => x.Origin))}."),
            };
        }

        // Each line of the output is a filter of the runner of one kind of entry point, so exactly one plugin is used.
        var applicable = this.entryPoints.Where(x => File.Exists(Path.Combine(assemblyDirectory, x.FrameworkAssemblyName + AssemblyExtension))).ToArray();
        return applicable switch
        {
            [] => R.Error($"No entry point plugin applies to '{assemblyDirectory}'. The entry point plugins are: {DescribeFrameworks(this.entryPoints)}. Choose one with {EntryPointsOption}."),
            [var match] => Create<IEntryPointPlugin>(match),
            _ => R.Error($"More than one entry point plugin applies to '{assemblyDirectory}': {Describe(applicable)}. Choose one with {EntryPointsOption}."),
        };
    }

    private static bool IsToolAssembly(string path)
    {
        return File.Exists(Path.Combine(AppContext.BaseDirectory, Path.GetFileName(path)));
    }

    private static Func<object> CreateBuiltIn(Type pluginType)
    {
        return () => Activator.CreateInstance(pluginType)!;
    }

    private static PluginReference CreateReference(string path, PluginDeclaration declaration, Dictionary<string, Assembly> loadedAssemblies)
    {
        return new PluginReference(declaration.Kind, declaration.Name, path, declaration.FrameworkAssemblyName, () =>
        {
            if (declaration.TypeAssemblyName != declaration.AssemblyName)
            {
                throw new TypeLoadException($"The type '{declaration.TypeName}' is declared in '{declaration.TypeAssemblyName}' and not in the plugin assembly.");
            }

            if (!loadedAssemblies.TryGetValue(path, out var assembly))
            {
                assembly = new PluginLoadContext(path).LoadFromAssemblyPath(path);
                loadedAssemblies.Add(path, assembly);
            }

            var type = assembly.GetType(declaration.TypeName, false) ?? throw new TypeLoadException($"The assembly has no type '{declaration.TypeName}'.");
            return Activator.CreateInstance(type)!;
        });
    }

    private static R<TPlugin, string> Create<TPlugin>(PluginReference reference)
        where TPlugin : class
    {
        try
        {
            return reference.Create() is TPlugin plugin
                ? R.Success(plugin)
                : R.Error($"The plugin '{reference.Name}' of {reference.Origin} does not implement {typeof(TPlugin).Name}.");
        }
        catch (Exception exception) when (exception is TargetInvocationException or TypeLoadException or FileLoadException or FileNotFoundException or BadImageFormatException or MissingMethodException or MemberAccessException)
        {
            var reason = exception is TargetInvocationException { InnerException: { } innerException } ? innerException.Message : exception.Message;
            return R.Error($"The plugin '{reference.Name}' of {reference.Origin} could not be created: {reason}");
        }
    }

    private static string Describe(IEnumerable<PluginReference> plugins)
    {
        return string.Join(", ", plugins.Select(x => x.Origin == BuiltIn ? x.Name : $"{x.Name} ({x.Origin})"));
    }

    private static string DescribeFrameworks(IEnumerable<PluginReference> plugins)
    {
        return string.Join(", ", plugins.Select(x => $"{x.Name}, which applies with {x.FrameworkAssemblyName}{AssemblyExtension}"));
    }

    /// <summary>
    /// A plugin that can be created.
    /// </summary>
    /// <param name="Kind">The kind of plugin.</param>
    /// <param name="Name">The name that chooses the plugin.</param>
    /// <param name="Origin">Where the plugin is from: the tool or the path of its assembly.</param>
    /// <param name="FrameworkAssemblyName">The name of the assembly whose presence says that an entry point plugin applies, or <c>null</c> for a change source.</param>
    /// <param name="Create">Creates the plugin, which loads its assembly the first time.</param>
    private sealed record PluginReference(PluginKind Kind, string Name, string Origin, string? FrameworkAssemblyName, Func<object> Create);
}
