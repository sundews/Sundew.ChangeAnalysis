// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectIndexer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Indexes a project from its compilation.
/// </summary>
public static class ProjectIndexer
{
    /// <summary>
    /// Creates the index of the specified project. That binds all of the code of the project, which is what indexing spends its time on.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="entryPointProviders">The providers of the entry points that the index contains.</param>
    /// <param name="codeBaseAssemblyNames">The names of the assemblies of the projects that make up the code base. What the project uses of other assemblies is not indexed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The index of the project.</returns>
    public static ProjectIndex Create(
        CodeProject project,
        IEnumerable<IEntryPointProvider> entryPointProviders,
        IEnumerable<string> codeBaseAssemblyNames,
        CancellationToken cancellationToken = default)
    {
        var compilation = project.Compilation;
        var builder = new ProjectIndexBuilder(compilation, codeBaseAssemblyNames);
        Parallel.ForEach(
            compilation.SyntaxTrees,
            new ParallelOptions { CancellationToken = cancellationToken },
            syntaxTree => builder.Add(compilation.GetSemanticModel(syntaxTree), cancellationToken));
        return builder.Build(project.FilePath, entryPointProviders, cancellationToken);
    }

    /// <summary>
    /// Gets the entry points of the specified project the way its index contains them, without indexing the project.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="entryPointProviders">The providers of the entry points.</param>
    /// <param name="codeBaseAssemblyNames">The names of the assemblies of the projects that make up the code base.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entry points, ordered by kind and name.</returns>
    public static ImmutableArray<IndexedEntryPoint> GetEntryPoints(
        CodeProject project,
        IEnumerable<IEntryPointProvider> entryPointProviders,
        IEnumerable<string> codeBaseAssemblyNames,
        CancellationToken cancellationToken = default)
    {
        var symbolTable = new SymbolTable(codeBaseAssemblyNames.Append(project.Compilation.Assembly.Name));
        return ProjectIndexBuilder.GetEntryPoints(project, entryPointProviders, symbolTable, cancellationToken);
    }
}
