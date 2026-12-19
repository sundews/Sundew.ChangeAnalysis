// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AnalyzerAssemblyLoader.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using Microsoft.CodeAnalysis;

/// <summary>
/// Loads the analyzer assemblies that the compiler arguments name, each directory in a load context of its own, see <see cref="AnalyzerDirectoryLoadContext"/>.
/// </summary>
internal sealed class AnalyzerAssemblyLoader : IAnalyzerAssemblyLoader
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly ConcurrentDictionary<string, AnalyzerDirectoryLoadContext> contexts = new(PathComparer);

    /// <inheritdoc/>
    public void AddDependencyLocation(string fullPath)
    {
        // The assemblies next to an analyzer are found by its load context.
    }

    /// <inheritdoc/>
    public Assembly LoadFromPath(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath)!;
        return this.contexts.GetOrAdd(directory, x => new AnalyzerDirectoryLoadContext(x)).LoadFromAssemblyPath(fullPath);
    }
}
