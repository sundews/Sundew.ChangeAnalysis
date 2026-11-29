// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CompilationProjectSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A project that is indexed from its compilation, at the time its index is first needed.
/// Indexing a project means binding all of its code, which is what an analysis of compilations spends its time on,
/// and a change often impacts only few projects.
/// </summary>
internal sealed class CompilationProjectSource : ProjectSource
{
    private readonly CodeProject project;
    private readonly IReadOnlyList<IEntryPointProvider> entryPointProviders;
    private readonly IReadOnlyCollection<string> codeBaseAssemblyNames;
    private ProjectIndex? index;
    private ImmutableArray<IndexedEntryPoint> entryPoints;

    public CompilationProjectSource(CodeProject project, IReadOnlyList<IEntryPointProvider> entryPointProviders, IReadOnlyCollection<string> codeBaseAssemblyNames)
        : base(
            project.Compilation.Assembly.Name,
            project.FilePath,
            project.Compilation.SourceModule.ReferencedAssemblySymbols.Select(x => x.Name).Where(codeBaseAssemblyNames.Contains),
            project.Compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default)
    {
        this.project = project;
        this.entryPointProviders = entryPointProviders;
        this.codeBaseAssemblyNames = codeBaseAssemblyNames;
    }

    public override IEnumerable<string> FilePaths => this.project.Compilation.SyntaxTrees.Select(x => x.FilePath);

    public override bool HasFileDeclarations => true;

    public override ProjectIndex GetIndex(CancellationToken cancellationToken)
    {
        return this.index ??= ProjectIndexer.Create(this.project, this.entryPointProviders, this.codeBaseAssemblyNames, cancellationToken);
    }

    public override ImmutableArray<IndexedEntryPoint> GetEntryPoints(CancellationToken cancellationToken)
    {
        if (this.index != null)
        {
            return this.index.EntryPoints;
        }

        if (this.entryPoints.IsDefault)
        {
            this.entryPoints = ProjectIndexer.GetEntryPoints(this.project, this.entryPointProviders, this.codeBaseAssemblyNames, cancellationToken);
        }

        return this.entryPoints;
    }
}
