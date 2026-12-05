// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAnalyzer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.Analysis;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Analyzes which entry points of a code base are impacted by a set of changes.
/// <list type="number">
/// <item>The changes are resolved to the symbols they affect: the members and types whose declarations changed.</item>
/// <item>The impact spreads from a symbol to the symbols that reference it. It crosses abstractions:
/// a symbol that implements or overrides another one impacts that one too, because code that uses an abstraction may run any of its implementations.</item>
/// <item>The entry points that the impact reaches are reported, with the path that leads from each of them to a change.</item>
/// </list>
/// The code base is either the indexes that were read from the assemblies of its projects, or the compilations of its projects, which are then indexed as far as the changes reach.
/// </summary>
public sealed class ImpactAnalyzer
{
    private readonly IReadOnlyList<IEntryPointProvider> entryPointProviders;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImpactAnalyzer"/> class.
    /// </summary>
    /// <param name="entryPointProviders">The providers of the entry points that the analysis looks for.</param>
    public ImpactAnalyzer(params IEntryPointProvider[] entryPointProviders)
        : this((IEnumerable<IEntryPointProvider>)entryPointProviders)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ImpactAnalyzer"/> class.
    /// </summary>
    /// <param name="entryPointProviders">The providers of the entry points that the analysis looks for.</param>
    public ImpactAnalyzer(IEnumerable<IEntryPointProvider> entryPointProviders)
    {
        this.entryPointProviders = entryPointProviders.ToArray();
    }

    /// <summary>
    /// Gets the changes of the specified change source and analyzes which entry points of the code base they impact.
    /// </summary>
    /// <param name="changeSource">The change source.</param>
    /// <param name="codeBase">The code base as it is after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis, or the reason the changes could not be determined.</returns>
    public async Task<R<ImpactAnalysisResult, ChangeSourceError>> AnalyzeAsync(IChangeSource changeSource, CodeBase codeBase, CancellationToken cancellationToken = default)
    {
        var changes = await changeSource.GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!changes.TryGet(out var changeSet, out var error))
        {
            return R.Error(error);
        }

        return R.Success(await this.AnalyzeAsync(changeSet, codeBase, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets the changes of the specified change source and analyzes which entry points of the indexed code base they impact.
    /// </summary>
    /// <param name="changeSource">The change source.</param>
    /// <param name="codeBaseIndex">The indexes of the projects of the code base, as they were read from the assemblies that were built after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis, or the reason the changes could not be determined.</returns>
    public async Task<R<ImpactAnalysisResult, ChangeSourceError>> AnalyzeAsync(IChangeSource changeSource, CodeBaseIndex codeBaseIndex, CancellationToken cancellationToken = default)
    {
        var changes = await changeSource.GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!changes.TryGet(out var changeSet, out var error))
        {
            return R.Error(error);
        }

        return R.Success(await this.AnalyzeAsync(changeSet, codeBaseIndex, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes, without blocking the caller.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBase">The code base as it is after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis.</returns>
    public Task<ImpactAnalysisResult> AnalyzeAsync(ChangeSet changeSet, CodeBase codeBase, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => this.Analyze(changeSet, codeBase, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Analyzes which entry points of the indexed code base are impacted by the specified changes, without blocking the caller.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBaseIndex">The indexes of the projects of the code base, as they were read from the assemblies that were built after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis.</returns>
    public Task<ImpactAnalysisResult> AnalyzeAsync(ChangeSet changeSet, CodeBaseIndex codeBaseIndex, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => this.Analyze(changeSet, codeBaseIndex, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes.
    /// The entry points are those that the providers of this analyzer find in the projects.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBase">The code base as it is after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult Analyze(ChangeSet changeSet, CodeBase codeBase, CancellationToken cancellationToken = default)
    {
        var assemblyNames = codeBase.Projects.Select(x => x.Compilation.Assembly.Name).ToHashSet(StringComparer.Ordinal);
        return this.Analyze(
            changeSet,
            codeBase.Projects.Select(ProjectSource (x) => new CompilationProjectSource(x, this.entryPointProviders, assemblyNames)).ToArray(),
            FileSourceTextProvider.Instance,
            cancellationToken);
    }

    /// <summary>
    /// Analyzes which entry points of the indexed code base are impacted by the specified changes. No code is compiled for it.
    /// The entry points are those that the indexes contain, which were found when the projects were indexed.
    /// The providers of this analyzer create them from the indexes again. An entry point of a kind that none of them knows is reported as a <see cref="GenericEntryPoint"/>.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBaseIndex">The indexes of the projects of the code base, as they were read from the assemblies that were built after the changes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult Analyze(ChangeSet changeSet, CodeBaseIndex codeBaseIndex, CancellationToken cancellationToken = default)
    {
        return this.Analyze(changeSet, codeBaseIndex.Projects.Select(ProjectSource (x) => new IndexedProjectSource(x)).ToArray(), codeBaseIndex.SourceTexts, cancellationToken);
    }

    private static bool TryGetPath(
        IndexedEntryPoint entryPoint,
        ProjectSource source,
        IReadOnlyList<ResolvedChange> changes,
        CodeBaseModel model,
        Dictionary<int, Impact> impacts,
        out ValueArray<ImpactStep> path)
    {
        path = default;
        if (entryPoint.Declaration is not { } declaration)
        {
            return false;
        }

        var steps = ImmutableArray.CreateBuilder<ImpactStep>();
        var node = GetImpacted(model.GetNode(declaration.Id), model, impacts);
        if (node == CodeBaseModel.NoNode)
        {
            // The entry point is not impacted by what its code references, but it may be by what runs it: what its provider says it depends on, and its project.
            node = entryPoint.Dependencies
                .Append(SymbolId.ForAssembly(source.AssemblyName))
                .Select(x => GetImpacted(model.GetNode(x), model, impacts))
                .FirstOrDefault(x => x != CodeBaseModel.NoNode, CodeBaseModel.NoNode);
            if (node == CodeBaseModel.NoNode)
            {
                return false;
            }

            // The project of the entry point may not be part of the model, so the entry point is described by what was found with it.
            steps.Add(new ImpactStep(declaration, ImpactCause._Dependency));
        }

        while (true)
        {
            var codeSymbol = model.GetCodeSymbol(node);
            switch (impacts.GetValueOrDefault(node))
            {
                case Impact.Changed changed:
                    var change = changes[changed.Change];
                    steps.Add(new ImpactStep(codeSymbol, ImpactCause._Changed(change.Kind, change.FilePath)));
                    path = steps.ToImmutable();
                    return true;
                case Impact.Dependent dependent:
                    steps.Add(new ImpactStep(codeSymbol, GetCause(dependent.Kind)));
                    node = dependent.DependsOn;
                    break;
                case Impact.None:
                    return false;
            }
        }
    }

    private static int GetImpacted(int node, CodeBaseModel model, Dictionary<int, Impact> impacts)
    {
        // A symbol that its project has no declaration for is impacted when the type that stands in for it is.
        if (model.TryGetRedirect(node, out var target) && impacts.ContainsKey(target))
        {
            return target;
        }

        return impacts.ContainsKey(node) ? node : CodeBaseModel.NoNode;
    }

    private static ImpactCause GetCause(DependencyKind dependencyKind)
    {
        return dependencyKind switch
        {
            DependencyKind.Reference => ImpactCause._Reference,
            DependencyKind.Implementation => ImpactCause._Implementation,
            DependencyKind.Member => ImpactCause._Member,
            _ => throw new ArgumentOutOfRangeException(nameof(dependencyKind), dependencyKind, null),
        };
    }

    private ImpactAnalysisResult Analyze(ChangeSet changeSet, IReadOnlyList<ProjectSource> sources, ISourceTextProvider sourceTexts, CancellationToken cancellationToken)
    {
        var model = new CodeBaseModel(sources);
        var namedDeclarationFinder = new NamedDeclarationFinder(model);
        var (changes, unanalyzedChanges, changedConstants) = new ChangeResolver(model, namedDeclarationFinder, sourceTexts).Resolve(changeSet, cancellationToken);
        if (changedConstants.Count > 0)
        {
            // An assembly does not say what uses a constant, so that is found in the sources before the impact is followed.
            new ConstantUsageResolver(model, namedDeclarationFinder, sourceTexts).AddUsages(changedConstants, cancellationToken);
        }

        var impacts = ImpactPropagator.Propagate(changes, model, cancellationToken);

        // A project that is built for several target frameworks declares its entry points once for each of them.
        var entryPoints = new HashSet<EntryPoint>();
        var impactedEntryPoints = new Dictionary<EntryPoint, ImpactedEntryPoint>();
        foreach (var source in sources)
        {
            foreach (var indexedEntryPoint in source.GetEntryPoints(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryPoint = this.CreateEntryPoint(indexedEntryPoint);
                entryPoints.Add(entryPoint);
                if (!impactedEntryPoints.ContainsKey(entryPoint) && TryGetPath(indexedEntryPoint, source, changes, model, impacts, out var path))
                {
                    impactedEntryPoints.Add(entryPoint, new ImpactedEntryPoint(entryPoint, path));
                }
            }
        }

        return new ImpactAnalysisResult(
            changes.Select(x => new AffectedSymbol(model.GetCodeSymbol(x.Node), x.Kind, x.FilePath, x.IsPropagated)).ToValueArray(),
            impactedEntryPoints.Values.OrderBy(x => x.EntryPoint.Name, StringComparer.Ordinal).ThenBy(x => x.EntryPoint.Symbol.Id, StringComparer.Ordinal).ToValueArray(),
            entryPoints.OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Symbol.Id, StringComparer.Ordinal).ToValueArray(),
            unanalyzedChanges.ToValueArray());
    }

    private EntryPoint CreateEntryPoint(IndexedEntryPoint indexedEntryPoint)
    {
        foreach (var entryPointProvider in this.entryPointProviders)
        {
            if (entryPointProvider.Kind == indexedEntryPoint.Kind && entryPointProvider.Create(indexedEntryPoint.Symbol, indexedEntryPoint.Name, indexedEntryPoint.Values) is { } entryPoint)
            {
                return entryPoint;
            }
        }

        return new GenericEntryPoint(indexedEntryPoint.Symbol, indexedEntryPoint.Name, indexedEntryPoint.Kind, indexedEntryPoint.Values.ToValueArray());
    }
}
