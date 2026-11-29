// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginLoadContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// Loads a plugin and its dependencies. It keeps the versions of the dependencies of plugins apart; it is not a security boundary, because a plugin runs with the rights of the tool.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private const string AssemblyExtension = ".dll";
    private static readonly string ToolDirectory = AppContext.BaseDirectory;
    private readonly AssemblyDependencyResolver resolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginLoadContext"/> class.
    /// </summary>
    /// <param name="pluginPath">The path of the plugin assembly. Its dependencies are found from its dependencies file and its directory, and nowhere else.</param>
    public PluginLoadContext(string pluginPath)
        : base(Path.GetFileName(pluginPath))
    {
        this.resolver = new AssemblyDependencyResolver(pluginPath);
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // An assembly that the tool has, among them the ones that declare the plugin interfaces, is the tool's,
        // so that the tool and the plugin agree on the types they share. A plugin that brings its own copy of one is given the tool's.
        if (assemblyName.Name != null && File.Exists(Path.Combine(ToolDirectory, assemblyName.Name + AssemblyExtension)))
        {
            return null;
        }

        var path = this.resolver.ResolveAssemblyToPath(assemblyName);
        return path == null ? null : this.LoadFromAssemblyPath(path);
    }

    /// <inheritdoc/>
    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = this.resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path == null ? 0 : this.LoadUnmanagedDllFromPath(path);
    }
}
