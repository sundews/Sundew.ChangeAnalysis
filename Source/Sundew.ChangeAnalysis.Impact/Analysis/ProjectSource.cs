// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A project of the code base that is analyzed, and where its index comes from: the assembly that it was compiled to, or its compilation.
/// What is known without the index is what tells whether the index is needed at all.
/// </summary>
internal abstract class ProjectSource
{
    private readonly HashSet<string> referencedAssemblies;

    protected ProjectSource(string assemblyName, string? projectFilePath, IEnumerable<string> referencedAssemblies, CSharpParseOptions parseOptions)
    {
        this.AssemblyName = assemblyName;
        this.ProjectFilePath = projectFilePath;
        this.referencedAssemblies = new HashSet<string>(referencedAssemblies, StringComparer.Ordinal);
        this.ParseOptions = parseOptions;
    }

    /// <summary>
    /// Gets the name of the assembly of the project.
    /// </summary>
    public string AssemblyName { get; }

    /// <summary>
    /// Gets the path of the project file, if it is known.
    /// </summary>
    public string? ProjectFilePath { get; }

    /// <summary>
    /// Gets the names of the assemblies of the code base that the project references.
    /// </summary>
    public IReadOnlyCollection<string> ReferencedAssemblies => this.referencedAssemblies;

    /// <summary>
    /// Gets the options the project parses its files with.
    /// </summary>
    public CSharpParseOptions ParseOptions { get; }

    /// <summary>
    /// Gets the paths of the source files of the project.
    /// </summary>
    public abstract IEnumerable<string> FilePaths { get; }

    /// <summary>
    /// Gets a value indicating whether the index of the project says what its files declare and what uses a constant.
    /// An index that was read from an assembly says neither: what a file declares is then found by its names, and what uses a constant in the sources.
    /// </summary>
    public abstract bool HasFileDeclarations { get; }

    /// <summary>
    /// Gets a value indicating whether the project references the assembly with the specified name.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <returns><c>true</c>, if the project references the assembly, otherwise <c>false</c>.</returns>
    public bool References(string assemblyName)
    {
        return this.referencedAssemblies.Contains(assemblyName);
    }

    /// <summary>
    /// Gets the index of the project.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The index.</returns>
    public abstract ProjectIndex GetIndex(CancellationToken cancellationToken);

    /// <summary>
    /// Gets the entry points of the project, which does not take its whole index.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entry points.</returns>
    public abstract ImmutableArray<IndexedEntryPoint> GetEntryPoints(CancellationToken cancellationToken);
}
