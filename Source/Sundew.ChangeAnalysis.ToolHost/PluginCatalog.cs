// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginCatalog.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Sundew.Base;
using Sundew.ChangeAnalysis.Plugins;

/// <summary>
/// The plugins that a tool can use: those that are part of it, and those of the assemblies that were given with <c>--plugins</c>, which are the only ones that are loaded.
/// An assembly is not loaded until one of its plugins is chosen, so no code of a plugin that is not used runs.
/// What the kinds of plugin are and how one of a kind is chosen is up to the tool, except for the change sources, which every tool chooses by their scheme.
/// </summary>
internal sealed class PluginCatalog
{
    /// <summary>
    /// The origin of the plugins that are part of the tool.
    /// </summary>
    public const string BuiltIn = "the tool";

    /// <summary>
    /// The extension of an assembly.
    /// </summary>
    public const string AssemblyExtension = ".dll";

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly ImmutableArray<PluginReference> plugins;

    private PluginCatalog(ImmutableArray<PluginReference> plugins)
    {
        this.plugins = plugins;
    }

    /// <summary>
    /// Creates the catalog of the plugins of the tool and of the specified paths.
    /// </summary>
    /// <param name="builtInAssemblies">The assemblies of the tool that declare plugins.</param>
    /// <param name="kinds">The kinds of plugin that the tool uses.</param>
    /// <param name="pluginPaths">The paths of plugin assemblies, and of directories whose assemblies are read, but not those of their subdirectories.</param>
    /// <returns>The catalog, or what is wrong with a path.</returns>
    public static R<PluginCatalog, string> Create(IEnumerable<Assembly> builtInAssemblies, IReadOnlyList<PluginKind> kinds, IEnumerable<string> pluginPaths)
    {
        var plugins = new List<PluginReference>();

        // The plugins that are part of the tool are declared the same way as the others.
        foreach (var assembly in builtInAssemblies.Distinct())
        {
            foreach (var attribute in assembly.GetCustomAttributesData())
            {
                var kind = kinds.FirstOrDefault(x => x.AttributeName == attribute.AttributeType.FullName);
                var arguments = attribute.ConstructorArguments;
                if (kind != null && arguments.Count >= 2 && arguments[0].Value is string name && arguments[1].Value is Type pluginType)
                {
                    plugins.Add(new PluginReference(kind, name, BuiltIn, arguments.Count > 2 ? arguments[2].Value as string : null, () => Activator.CreateInstance(pluginType)!));
                }
            }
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

                var declarations = PluginMetadataReader.Read(fullPath, kinds);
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
                    plugins.AddRange(PluginMetadataReader.Read(filePath, kinds).Select(x => CreateReference(filePath, x, loadedAssemblies)));
                }
            }
            else
            {
                return R.Error($"The plugin path '{pluginPath}' does not exist.");
            }
        }

        return R.Success(new PluginCatalog(plugins.ToImmutableArray()));
    }

    /// <summary>
    /// Creates a plugin.
    /// </summary>
    /// <typeparam name="TPlugin">The type that the plugin must implement.</typeparam>
    /// <param name="reference">The plugin.</param>
    /// <returns>The plugin, or why it could not be created.</returns>
    public static R<TPlugin, string> Create<TPlugin>(PluginReference reference)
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

    /// <summary>
    /// Describes plugins for a message: by their names, with where they are from when that is not the tool.
    /// </summary>
    /// <param name="plugins">The plugins.</param>
    /// <returns>The description.</returns>
    public static string Describe(IEnumerable<PluginReference> plugins)
    {
        return string.Join(", ", plugins.Select(x => x.Origin == BuiltIn ? x.Name : $"{x.Name} ({x.Origin})"));
    }

    /// <summary>
    /// Gets the plugins of a kind.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The plugins, those of the tool first.</returns>
    public IEnumerable<PluginReference> GetPlugins(PluginKind kind)
    {
        return this.plugins.Where(x => x.Kind == kind);
    }

    /// <summary>
    /// Creates the change source plugin of the specified scheme.
    /// </summary>
    /// <param name="scheme">The scheme, which is what comes before the <c>#</c> of <c>--since</c>.</param>
    /// <returns>The plugin, or why there is none.</returns>
    public R<IChangeSourcePlugin, string> GetChangeSource(string scheme)
    {
        var changeSources = this.GetPlugins(PluginKind.ChangeSource).ToArray();
        var matches = changeSources.Where(x => string.Equals(x.Name, scheme, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches switch
        {
            [] => R.Error($"No change source is called '{scheme}'. The change sources are: {Describe(changeSources)}."),
            [var match] => Create<IChangeSourcePlugin>(match),
            _ => R.Error($"More than one plugin is the change source '{scheme}': {string.Join(", ", matches.Select(x => x.Origin))}."),
        };
    }

    private static bool IsToolAssembly(string path)
    {
        return File.Exists(Path.Combine(AppContext.BaseDirectory, Path.GetFileName(path)));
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
}
