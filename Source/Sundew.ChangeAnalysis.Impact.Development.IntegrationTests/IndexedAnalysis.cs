// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedAnalysis.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Runs an analysis the four ways a code base can be given to it, and requires them to agree:
/// <list type="number">
/// <item>The compilations of the projects, which are indexed as far as the changes reach. The compiler knows everything about the code, so this is what the others are compared to.</item>
/// <item>The indexes of the compilations, which are whole and are analyzed without the compilations.</item>
/// <item>The indexes of projects that reference each other by their assemblies, which is how a build compiles a project.
/// A project then sees another project as metadata, where what the compiler declared for a type looks like any other member.</item>
/// <item>The assemblies that the projects are compiled to, which is what the analysis of a build reads.
/// They have to give the same impacted entry points, except where a test says what they give instead, see <see cref="FromAssemblies"/>.</item>
/// </list>
/// So every test of the analysis also tests the analysis of a code base that was built, and how an assembly is read is checked against what the compiler knows.
/// </summary>
internal static class IndexedAnalysis
{
    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBase">The code base, whose projects reference each other by their compilations.</param>
    /// <param name="entryPointProvider">The provider of the entry points.</param>
    /// <param name="assemblyEntryPointProvider">The provider that finds the same entry points in a compiled assembly.</param>
    /// <param name="fromAssemblies">What the analysis of the assemblies gives, when that is not what the analysis of the compilations gives.</param>
    /// <returns>The result of the analysis of the compilations, which the other ways of analyzing agree with.</returns>
    public static ImpactAnalysisResult Analyze(
        ChangeSet changeSet,
        CodeBase codeBase,
        IEntryPointProvider entryPointProvider,
        IAssemblyEntryPointProvider assemblyEntryPointProvider,
        FromAssemblies? fromAssemblies = null)
    {
        var impactAnalyzer = new ImpactAnalyzer(entryPointProvider);
        var result = impactAnalyzer.Analyze(changeSet, codeBase);
        var expected = Describe(result);
        var indexedResult = Describe(impactAnalyzer.Analyze(changeSet, CreateIndex(codeBase, entryPointProvider)));
        if (indexedResult != expected)
        {
            throw new InvalidOperationException(GetMessage("the indexes of the projects", expected, indexedResult));
        }

        var metadataResult = Describe(impactAnalyzer.Analyze(changeSet, CreateIndex(ReferenceAssemblies(codeBase), entryPointProvider)));
        if (metadataResult != expected)
        {
            throw new InvalidOperationException(GetMessage("the indexes of projects that reference each other by their assemblies", expected, metadataResult));
        }

        // An assembly names its symbols in its own way and takes other paths to a change, so what is compared is which entry points there are and which of them are impacted.
        var assemblyResult = AssemblyAnalysis.Analyze(changeSet, codeBase, entryPointProvider, assemblyEntryPointProvider);
        var expectedFromAssemblies = DescribeEntryPoints(
            fromAssemblies?.ImpactedEntryPoints ?? result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name),
            result.EntryPoints.Select(x => x.Name));
        var fromAssembliesResult = DescribeEntryPoints(assemblyResult.ImpactedEntryPoints.Select(x => x.EntryPoint.Name), assemblyResult.EntryPoints.Select(x => x.Name));
        if (fromAssembliesResult != expectedFromAssemblies)
        {
            var whatIsExpected = fromAssemblies == null ? "the analysis of the compilations" : "what the test says the assemblies give";
            throw new InvalidOperationException(
                $"The analysis of the assemblies of the projects differs from {whatIsExpected}.{Environment.NewLine}Expected:{Environment.NewLine}{expectedFromAssemblies}{Environment.NewLine}Assemblies:{Environment.NewLine}{fromAssembliesResult}{Environment.NewLine}{Describe(assemblyResult)}");
        }

        if (fromAssemblies != null && fromAssembliesResult == DescribeEntryPoints(result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name), result.EntryPoints.Select(x => x.Name)))
        {
            throw new InvalidOperationException("The test says that the assemblies give something else than the compilations, and they give the same.");
        }

        return result;
    }

    /// <summary>
    /// Creates the indexes of the projects of the specified code base.
    /// </summary>
    /// <param name="codeBase">The code base.</param>
    /// <param name="entryPointProvider">The provider of the entry points.</param>
    /// <returns>The indexes of the projects.</returns>
    public static CodeBaseIndex CreateIndex(CodeBase codeBase, IEntryPointProvider entryPointProvider)
    {
        var assemblyNames = codeBase.Projects.Select(x => x.Compilation.Assembly.Name).Distinct().ToArray();
        return new CodeBaseIndex(codeBase.Projects.Select(x => ProjectIndexer.Create(x, [entryPointProvider], assemblyNames)).ToArray());
    }

    /// <summary>
    /// Creates the code base in which the projects reference the assemblies of each other and not their compilations, as in a build.
    /// The assemblies are reference assemblies: they contain no private members and no code.
    /// </summary>
    /// <param name="codeBase">The code base, whose projects reference each other by their compilations and are in the order they depend on each other.</param>
    /// <returns>The code base.</returns>
    public static CodeBase ReferenceAssemblies(CodeBase codeBase)
    {
        var assemblies = new Dictionary<Compilation, MetadataReference>();
        var projects = new List<CodeProject>();
        foreach (var project in codeBase.Projects)
        {
            var compilation = project.Compilation.WithReferences(
                project.Compilation.References.Select(x => x is CompilationReference compilationReference ? assemblies[compilationReference.Compilation] : x));
            using var stream = new MemoryStream();
            var emitResult = compilation.Emit(stream, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false));
            if (!emitResult.Success)
            {
                throw new InvalidOperationException($"The project {project.Name} could not be emitted:{Environment.NewLine}{string.Join(Environment.NewLine, emitResult.Diagnostics)}");
            }

            assemblies.Add(project.Compilation, MetadataReference.CreateFromImage(stream.ToArray()));
            projects.Add(project with { Compilation = compilation });
        }

        return new CodeBase(projects.ToArray());
    }

    /// <summary>
    /// Describes the specified result as text, so that two results can be compared and their difference be read.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The description.</returns>
    public static string Describe(ImpactAnalysisResult result)
    {
        var description = new StringBuilder();
        description.AppendLine("Affected:");
        foreach (var affectedSymbol in result.AffectedSymbols)
        {
            description.AppendLine($"  {affectedSymbol.Change} {affectedSymbol.Symbol.Kind} {affectedSymbol.Symbol.Name} [{affectedSymbol.Symbol.Id}] in {affectedSymbol.FilePath}");
        }

        description.AppendLine("Impacted:");
        foreach (var impactedEntryPoint in result.ImpactedEntryPoints)
        {
            description.AppendLine($"  {impactedEntryPoint.EntryPoint}");
            foreach (var step in impactedEntryPoint.Path)
            {
                description.AppendLine($"    {step.Cause.GetType().Name} {step.Symbol.Kind} {step.Symbol.Name} [{step.Symbol.Id}]");
            }
        }

        description.AppendLine("Entry points:");
        foreach (var entryPoint in result.EntryPoints)
        {
            description.AppendLine($"  {entryPoint}");
        }

        description.AppendLine("Unanalyzed:");
        foreach (var unanalyzedChange in result.UnanalyzedChanges)
        {
            description.AppendLine($"  {unanalyzedChange.Path}");
        }

        return description.ToString();
    }

    private static string DescribeEntryPoints(IEnumerable<string> impactedEntryPoints, IEnumerable<string> entryPoints)
    {
        return $"  Impacted: {string.Join(", ", impactedEntryPoints.Order(StringComparer.Ordinal))}{Environment.NewLine}  Entry points: {string.Join(", ", entryPoints.Order(StringComparer.Ordinal))}";
    }

    private static string GetMessage(string way, string expected, string actual)
    {
        return $"The analysis of {way} differs from the analysis of the compilations.{Environment.NewLine}Compilations:{Environment.NewLine}{expected}{Environment.NewLine}Indexes:{Environment.NewLine}{actual}";
    }
}
