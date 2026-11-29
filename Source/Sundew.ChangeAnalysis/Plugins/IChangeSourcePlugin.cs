// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IChangeSourcePlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Plugins;

using Sundew.Base;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Interface for implementing a change source of the <c>sia</c> tool, which an assembly declares with <see cref="ChangeSourcePluginAttribute"/>.
/// The tool analyzes the assemblies that a build compiled, so the changes are those that lead to the files that were built.
/// </summary>
public interface IChangeSourcePlugin
{
    /// <summary>
    /// Gets the root directory of the repository that contains the specified path. A build that is to give the same assemblies wherever it runs
    /// (<c>ContinuousIntegrationBuild</c>) writes it as <c>/_/</c> in the debug information, so the tool needs it to find the source files.
    /// </summary>
    /// <param name="path">The path that was given as <c>--repository</c>, or the current directory.</param>
    /// <returns>The root directory, or <c>null</c> when the path is not inside a repository that the plugin knows.</returns>
    string? GetRootDirectory(string path);

    /// <summary>
    /// Creates the change source.
    /// </summary>
    /// <param name="value">What follows the <c>#</c> of <c>--since</c>, such as the revision the changes are relative to.</param>
    /// <param name="path">The path that was given as <c>--repository</c>, or the current directory.</param>
    /// <returns>The change source, or what is wrong with the value.</returns>
    R<IChangeSource, string> Create(string value, string path);
}
