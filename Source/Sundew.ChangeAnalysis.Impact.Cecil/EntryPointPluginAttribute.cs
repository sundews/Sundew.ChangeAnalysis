// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EntryPointPluginAttribute.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System;

/// <summary>
/// Declares that an assembly provides a kind of entry point for the <c>sia</c> tool, such as the tests of a test framework, which is chosen with <c>--entry-points</c>.
/// The tool reads the attribute without loading the assembly, and creates the plugin only when it is the one that was asked for,
/// or, without <c>--entry-points</c>, when the assembly of its framework is among the assemblies that are analyzed.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class EntryPointPluginAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EntryPointPluginAttribute"/> class.
    /// </summary>
    /// <param name="name">The name that chooses the plugin, such as <c>tunit</c>.</param>
    /// <param name="pluginType">The type that implements <see cref="IEntryPointPlugin"/>. It is declared in the assembly that has the attribute and has a public constructor without parameters.</param>
    /// <param name="frameworkAssemblyName">The name of the assembly whose presence among the assemblies that are analyzed says that the plugin applies, such as <c>TUnit.Core</c>.</param>
    public EntryPointPluginAttribute(string name, Type pluginType, string frameworkAssemblyName)
    {
        this.Name = name;
        this.PluginType = pluginType;
        this.FrameworkAssemblyName = frameworkAssemblyName;
    }

    /// <summary>
    /// Gets the name that chooses the plugin.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the type that implements <see cref="IEntryPointPlugin"/>.
    /// </summary>
    public Type PluginType { get; }

    /// <summary>
    /// Gets the name of the assembly whose presence among the assemblies that are analyzed says that the plugin applies.
    /// </summary>
    public string FrameworkAssemblyName { get; }
}
