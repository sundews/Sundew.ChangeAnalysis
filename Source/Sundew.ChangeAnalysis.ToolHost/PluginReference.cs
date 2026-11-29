// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginReference.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using System;

/// <summary>
/// A plugin that can be created.
/// </summary>
/// <param name="Kind">The kind of plugin.</param>
/// <param name="Name">The name that chooses the plugin.</param>
/// <param name="Origin">Where the plugin is from: the tool or the path of its assembly.</param>
/// <param name="FrameworkAssemblyName">The name of the assembly whose presence says that the plugin applies, or <c>null</c>.</param>
/// <param name="Create">Creates the plugin, which loads its assembly the first time.</param>
internal sealed record PluginReference(PluginKind Kind, string Name, string Origin, string? FrameworkAssemblyName, Func<object> Create);
