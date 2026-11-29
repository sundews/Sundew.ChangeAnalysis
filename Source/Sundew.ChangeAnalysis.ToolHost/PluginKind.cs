// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using Sundew.ChangeAnalysis.Plugins;

/// <summary>
/// A kind of plugin of a tool, which assemblies declare with an attribute: the name that chooses the plugin first, then its type, and for some kinds the name of an assembly whose presence says that the plugin applies.
/// </summary>
/// <param name="AttributeName">The full name of the attribute that declares a plugin of the kind.</param>
internal sealed record PluginKind(string AttributeName)
{
    /// <summary>
    /// Gets the change sources, which both tools use.
    /// </summary>
    public static PluginKind ChangeSource { get; } = new(typeof(ChangeSourcePluginAttribute).FullName!);
}
