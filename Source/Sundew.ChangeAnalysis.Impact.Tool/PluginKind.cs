// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

/// <summary>
/// The kinds of plugin of the tool.
/// </summary>
internal enum PluginKind
{
    /// <summary>
    /// A change source, chosen with <c>--since</c>.
    /// </summary>
    ChangeSource,

    /// <summary>
    /// A kind of entry point, chosen with <c>--entry-points</c>.
    /// </summary>
    EntryPoint,
}
