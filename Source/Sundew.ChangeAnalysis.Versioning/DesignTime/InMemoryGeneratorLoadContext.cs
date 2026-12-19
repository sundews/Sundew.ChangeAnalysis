// --------------------------------------------------------------------------------------------------------------------
// <copyright file="InMemoryGeneratorLoadContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// Loads a source generator of a project of the repository, which was compiled in memory, with the assemblies of the projects it references, compiled in memory as well,
/// and those on disk that its compiler arguments reference. The assemblies of the compiler and of the framework are those of the process.
/// </summary>
internal sealed class InMemoryGeneratorLoadContext : AssemblyLoadContext
{
    private readonly IReadOnlyDictionary<string, byte[]> images;
    private readonly IReadOnlyDictionary<string, string> paths;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryGeneratorLoadContext"/> class.
    /// </summary>
    /// <param name="name">The name of the generator assembly.</param>
    /// <param name="images">The assemblies that were compiled in memory, by their simple names.</param>
    /// <param name="paths">The full paths of the referenced assemblies on disk, by their simple names.</param>
    public InMemoryGeneratorLoadContext(string name, IReadOnlyDictionary<string, byte[]> images, IReadOnlyDictionary<string, string> paths)
        : base($"Sundew.ChangeAnalysis.Versioning generator {name}")
    {
        this.images = images;
        this.paths = paths;
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name || AnalyzerDirectoryLoadContext.IsShared(name))
        {
            return null;
        }

        if (this.images.TryGetValue(name, out var image))
        {
            using var stream = new MemoryStream(image, false);
            return this.LoadFromStream(stream);
        }

        return this.paths.TryGetValue(name, out var path) && File.Exists(path) ? this.LoadFromAssemblyPath(path) : null;
    }
}
