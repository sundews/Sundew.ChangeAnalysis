// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSourcePluginAttribute.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Plugins;

using System;

/// <summary>
/// Declares that an assembly provides a change source for the <c>sia</c> tool, which is chosen by the scheme before the <c>#</c> of <c>--since</c>, such as <c>git#origin/main</c>.
/// The tool reads the attribute without loading the assembly, and creates the plugin only when its scheme is the one that was asked for.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ChangeSourcePluginAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeSourcePluginAttribute"/> class.
    /// </summary>
    /// <param name="scheme">The scheme that chooses the change source, such as <c>git</c>. It cannot contain a <c>#</c>.</param>
    /// <param name="pluginType">The type that implements <see cref="IChangeSourcePlugin"/>. It is declared in the assembly that has the attribute and has a public constructor without parameters.</param>
    public ChangeSourcePluginAttribute(string scheme, Type pluginType)
    {
        this.Scheme = scheme;
        this.PluginType = pluginType;
    }

    /// <summary>
    /// Gets the scheme that chooses the change source.
    /// </summary>
    public string Scheme { get; }

    /// <summary>
    /// Gets the type that implements <see cref="IChangeSourcePlugin"/>.
    /// </summary>
    public Type PluginType { get; }
}
