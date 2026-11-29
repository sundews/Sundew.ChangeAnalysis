// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// A plugin as an assembly declares it.
/// </summary>
/// <param name="Kind">The kind of plugin.</param>
/// <param name="Name">The name that chooses the plugin, such as the scheme of a change source or the name of an entry point plugin.</param>
/// <param name="TypeName">The full name of the type of the plugin.</param>
/// <param name="TypeAssemblyName">The name of the assembly that declares the type.</param>
/// <param name="AssemblyName">The name of the assembly that declares the plugin.</param>
/// <param name="FrameworkAssemblyName">The name of the assembly whose presence says that the plugin applies, or <c>null</c> for a kind of plugin that is always chosen by name.</param>
internal sealed record PluginDeclaration(PluginKind Kind, string Name, string TypeName, string TypeAssemblyName, string AssemblyName, string? FrameworkAssemblyName);
