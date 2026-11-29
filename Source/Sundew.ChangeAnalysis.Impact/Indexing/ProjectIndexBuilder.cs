// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectIndexBuilder.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Builds the index of a project from its compilation. The syntax trees can be added by several threads, in any order:
/// the index that is built does not depend on it.
/// </summary>
internal sealed class ProjectIndexBuilder
{
    private readonly Compilation compilation;
    private readonly SymbolTable symbolTable;
    private readonly ConcurrentDictionary<SyntaxTree, TreeIndex> treeIndexes = new();

    public ProjectIndexBuilder(Compilation compilation, IEnumerable<string> codeBaseAssemblyNames)
    {
        this.compilation = compilation;
        this.symbolTable = new SymbolTable(codeBaseAssemblyNames.Append(compilation.Assembly.Name));
    }

    /// <summary>
    /// Gets the entry points of the specified project.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="entryPointProviders">The providers of the entry points.</param>
    /// <param name="symbolTable">The symbol table of the project.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entry points, ordered by kind and name.</returns>
    public static ImmutableArray<IndexedEntryPoint> GetEntryPoints(
        CodeProject project,
        IEnumerable<IEntryPointProvider> entryPointProviders,
        SymbolTable symbolTable,
        CancellationToken cancellationToken)
    {
        var entryPoints = new List<IndexedEntryPoint>();
        foreach (var entryPointProvider in entryPointProviders)
        {
            foreach (var declaration in entryPointProvider.GetEntryPoints(project, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var declarationNode = symbolTable.GetNode(declaration.Symbol);
                var dependencies = declaration.Dependencies
                    .Select(symbolTable.GetNode)
                    .Where(x => x != SymbolTable.NoNode)
                    .Distinct()
                    .Select(x => symbolTable.Get(x).Id)
                    .ToImmutableArray();
                entryPoints.Add(new IndexedEntryPoint(
                    entryPointProvider.Kind,
                    declaration.EntryPoint.Symbol,
                    declaration.EntryPoint.Name,
                    entryPointProvider.GetValues(declaration.EntryPoint),
                    declarationNode == SymbolTable.NoNode ? null : CreateCodeSymbol(symbolTable.Get(declarationNode)),
                    dependencies));
            }
        }

        return entryPoints
            .OrderBy(x => x.Kind, StringComparer.Ordinal)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ThenBy(x => x.Symbol.Id, StringComparer.Ordinal)
            .ThenBy(x => x.Symbol.Assembly, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    /// <summary>
    /// Adds the syntax tree of the specified semantic model.
    /// </summary>
    /// <param name="semanticModel">The semantic model of a syntax tree of the compilation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void Add(SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (semanticModel.SyntaxTree.GetRoot(cancellationToken) is CompilationUnitSyntax compilationUnit)
        {
            this.treeIndexes[semanticModel.SyntaxTree] = new TreeIndexer(semanticModel, this.symbolTable, cancellationToken).Index(compilationUnit);
        }
    }

    /// <summary>
    /// Builds the index. The syntax trees of the compilation that have not been added are added first.
    /// </summary>
    /// <param name="projectFilePath">The path of the project file, if it is known.</param>
    /// <param name="entryPointProviders">The providers of the entry points.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The index of the project.</returns>
    public ProjectIndex Build(string? projectFilePath, IEnumerable<IEntryPointProvider> entryPointProviders, CancellationToken cancellationToken)
    {
        foreach (var syntaxTree in this.compilation.SyntaxTrees)
        {
            if (!this.treeIndexes.ContainsKey(syntaxTree))
            {
                this.Add(this.compilation.GetSemanticModel(syntaxTree), cancellationToken);
            }
        }

        var assembly = this.compilation.Assembly;
        this.symbolTable.MarkDeclared(this.symbolTable.GetNode(assembly));
        var entryPoints = GetEntryPoints(new CodeProject(assembly.Name, projectFilePath, this.compilation), entryPointProviders, this.symbolTable, cancellationToken);

        // Describing a symbol adds the types it refers to, so the table grows while it is gone through.
        var symbols = new List<IndexedSymbol>();
        for (var node = 0; node < this.symbolTable.Count; node++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            symbols.Add(this.CreateSymbol(node, assembly.Name));
        }

        // The nodes are numbered in the order the threads found them. Their positions are those of their ids, so that the same project always gets the same index.
        var positions = new int[symbols.Count];
        var position = 0;
        foreach (var node in Enumerable.Range(0, symbols.Count).OrderBy(x => symbols[x].Id.Assembly, StringComparer.Ordinal).ThenBy(x => symbols[x].Id.Id, StringComparer.Ordinal))
        {
            positions[node] = position++;
        }

        int GetPosition(int node) => node == SymbolTable.NoNode ? ProjectIndex.None : positions[node];

        var indexedSymbols = new IndexedSymbol[symbols.Count];
        for (var node = 0; node < symbols.Count; node++)
        {
            var symbol = symbols[node];
            indexedSymbols[positions[node]] = symbol with
            {
                ContainingType = GetPosition(symbol.ContainingType),
                BaseType = GetPosition(symbol.BaseType),
                Interfaces = symbol.Interfaces.Select(GetPosition).OrderBy(x => x).ToImmutableArray(),
            };
        }

        var files = ImmutableArray.CreateBuilder<IndexedFile>();
        var dependencies = ImmutableArray.CreateBuilder<IndexedDependency>();
        foreach (var syntaxTree in this.compilation.SyntaxTrees)
        {
            if (!this.treeIndexes.TryGetValue(syntaxTree, out var treeIndex))
            {
                continue;
            }

            // What a source generator adds has dependencies like any other code, but no file that can change.
            if (!string.IsNullOrEmpty(syntaxTree.FilePath))
            {
                files.Add(new IndexedFile(syntaxTree.FilePath, treeIndex.Declarations.Select(x => x with { Symbol = GetPosition(x.Symbol) }).ToImmutableArray()));
            }

            dependencies.AddRange(treeIndex.Dependencies.Select(x => new IndexedDependency(GetPosition(x.Dependent), GetPosition(x.DependsOn), x.Kind)));
        }

        var parseOptions = this.compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
        return new ProjectIndex(
            assembly.Name,
            projectFilePath,
            parseOptions.LanguageVersion.ToDisplayString(),
            parseOptions.PreprocessorSymbolNames.OrderBy(x => x, StringComparer.Ordinal).ToImmutableArray(),
            this.compilation.SourceModule.ReferencedAssemblySymbols
                .Where(x => this.symbolTable.IsDeclaredByCodeBase(x) && x.Name != assembly.Name)
                .Select(x => x.Name)
                .Distinct()
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToImmutableArray(),
            indexedSymbols.ToImmutableArray(),
            files.ToImmutable(),
            dependencies.ToImmutable(),
            entryPoints);
    }

    private static CodeSymbol CreateCodeSymbol((SymbolId Id, ISymbol Symbol) node)
    {
        return new CodeSymbol(node.Id, SymbolTable.GetName(node.Symbol), SymbolTable.GetKind(node.Symbol));
    }

    private IndexedSymbol CreateSymbol(int node, string assemblyName)
    {
        var (id, symbol) = this.symbolTable.Get(node);
        var isDeclaredByProject = id.Assembly == assemblyName;
        var isMember = symbol is not (IAssemblySymbol or INamedTypeSymbol);
        var baseType = SymbolTable.NoNode;
        var interfaces = ImmutableArray<int>.Empty;
        if (isDeclaredByProject && symbol is INamedTypeSymbol type)
        {
            baseType = this.symbolTable.GetNode(type.BaseType);
            interfaces = type.AllInterfaces.Select(x => this.symbolTable.GetNode(x)).Where(x => x != SymbolTable.NoNode).Distinct().ToImmutableArray();
        }

        // The positions are nodes until all symbols are known.
        return new IndexedSymbol(
            id,
            SymbolTable.GetKind(symbol),
            isDeclaredByProject ? SymbolTable.GetName(symbol) : string.Empty,
            isDeclaredByProject && isMember ? symbol.Name : string.Empty,
            symbol is IAssemblySymbol ? SymbolTable.NoNode : this.symbolTable.GetNode(symbol.ContainingType),
            baseType,
            interfaces,
            isDeclaredByProject && this.symbolTable.IsDeclared(node),
            isDeclaredByProject && isMember && (symbol.IsVirtual || symbol.IsAbstract || symbol.IsOverride));
    }
}
