// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MetadataReferenceCache.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;

/// <summary>
/// The references to assemblies on disk, read once for all compilations, by their paths and properties.
/// </summary>
internal sealed class MetadataReferenceCache
{
    private readonly ConcurrentDictionary<(string Path, string Aliases, bool EmbedInteropTypes), MetadataReference> references = new();

    /// <summary>
    /// Gets the reference to an assembly.
    /// </summary>
    /// <param name="path">The full path of the assembly.</param>
    /// <param name="properties">The properties of the reference.</param>
    /// <returns>The reference.</returns>
    public MetadataReference Get(string path, MetadataReferenceProperties properties)
    {
        var key = (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? path.ToUpperInvariant() : path, string.Join(",", properties.Aliases.Order(StringComparer.Ordinal)), properties.EmbedInteropTypes);
        return this.references.GetOrAdd(key, _ => MetadataReference.CreateFromFile(path, properties));
    }
}
