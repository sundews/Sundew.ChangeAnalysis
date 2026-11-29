// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyAnalysis.cs" company="Sundews">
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
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Mono.Cecil;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Analyzes a code base the way a build is analyzed: each project is compiled to an assembly with its debug information, and the assemblies are read.
/// </summary>
internal static class AssemblyAnalysis
{
    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes, from the assemblies of its projects.
    /// </summary>
    /// <param name="changeSet">The changes.</param>
    /// <param name="codeBase">The code base.</param>
    /// <param name="entryPointProvider">The provider that creates the entry points of the indexes.</param>
    /// <param name="assemblyEntryPointProvider">The provider that finds the entry points in an assembly.</param>
    /// <returns>The result of the analysis.</returns>
    public static ImpactAnalysisResult Analyze(ChangeSet changeSet, CodeBase codeBase, IEntryPointProvider entryPointProvider, IAssemblyEntryPointProvider assemblyEntryPointProvider)
    {
        return new ImpactAnalyzer(entryPointProvider).Analyze(changeSet, CreateIndex(codeBase, assemblyEntryPointProvider));
    }

    /// <summary>
    /// Creates the indexes of the specified code base from the assemblies of its projects.
    /// </summary>
    /// <param name="codeBase">The code base, whose projects are in the order they depend on each other.</param>
    /// <param name="assemblyEntryPointProvider">The provider that finds the entry points in an assembly.</param>
    /// <returns>The indexes of the projects. The source files are read from the code base, because they are not on disk.</returns>
    public static CodeBaseIndex CreateIndex(CodeBase codeBase, IAssemblyEntryPointProvider assemblyEntryPointProvider)
    {
        // Each project is emitted the way a build does: an assembly and its debug information. A project refers to another one by the name of its assembly.
        var assemblyNames = codeBase.Projects.Select(x => x.Compilation.Assembly.Name).Distinct().ToArray();
        using var assemblyResolver = new CodeBaseAssemblyResolver();
        var indexes = new List<ProjectIndex>();
        foreach (var project in codeBase.Projects)
        {
            // Debug information names the encoding of each source file, which a text that never was a file does not have.
            var compilation = project.Compilation;
            foreach (var syntaxTree in compilation.SyntaxTrees)
            {
                if (syntaxTree.Encoding == null)
                {
                    compilation = compilation.ReplaceSyntaxTree(syntaxTree, syntaxTree.WithChangedText(SourceText.From(syntaxTree.ToString(), Encoding.UTF8)));
                }
            }

            using var assemblyStream = new MemoryStream();
            using var symbolsStream = new MemoryStream();
            var emitResult = compilation.Emit(assemblyStream, symbolsStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            if (!emitResult.Success)
            {
                throw new InvalidOperationException($"The project {project.Name} could not be emitted:{Environment.NewLine}{string.Join(Environment.NewLine, emitResult.Diagnostics)}");
            }

            assemblyResolver.Add(assemblyStream.ToArray());
            assemblyStream.Position = 0;
            symbolsStream.Position = 0;

            // An assembly only refers to the assemblies it uses. Which projects a project references is what a build knows and says.
            var parseOptions = project.Compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
            indexes.Add(AssemblyIndexer.Create(
                assemblyStream,
                symbolsStream,
                assemblyResolver,
                assemblyNames,
                [assemblyEntryPointProvider],
                project.FilePath,
                parseOptions.LanguageVersion.ToDisplayString(),
                parseOptions.PreprocessorSymbolNames,
                referencedAssemblyNames: project.Compilation.References.OfType<CompilationReference>().Select(x => x.Compilation.Assembly.Name)));
        }

        return new CodeBaseIndex(indexes.ToArray()) { SourceTexts = new CodeBaseSourceTextProvider(codeBase) };
    }

    private sealed class CodeBaseSourceTextProvider : ISourceTextProvider
    {
        private readonly Dictionary<string, string> texts = new(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        public CodeBaseSourceTextProvider(CodeBase codeBase)
        {
            // A file that several projects have, as the ones a project is built from for several target frameworks, has the same text in all of them.
            foreach (var syntaxTree in codeBase.Projects.SelectMany(x => x.Compilation.SyntaxTrees))
            {
                if (Path.IsPathRooted(syntaxTree.FilePath))
                {
                    this.texts[Path.GetFullPath(syntaxTree.FilePath)] = syntaxTree.ToString();
                }
            }
        }

        public string? GetText(string filePath)
        {
            return this.texts.GetValueOrDefault(filePath);
        }
    }

    private sealed class CodeBaseAssemblyResolver : IAssemblyResolver
    {
        private readonly Dictionary<string, AssemblyDefinition> assemblies = new();
        private readonly DefaultAssemblyResolver frameworkResolver = new();

        public CodeBaseAssemblyResolver()
        {
            // The framework and the test framework that the projects of the tests are compiled against are those the tests run on.
            this.frameworkResolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
            this.frameworkResolver.AddSearchDirectory(AppContext.BaseDirectory);
        }

        public void Add(byte[] assemblyImage)
        {
            var assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(assemblyImage), new ReaderParameters { AssemblyResolver = this });
            if (this.assemblies.Remove(assembly.Name.Name, out var replacedAssembly))
            {
                replacedAssembly.Dispose();
            }

            this.assemblies.Add(assembly.Name.Name, assembly);
        }

        public AssemblyDefinition Resolve(AssemblyNameReference name)
        {
            return this.assemblies.TryGetValue(name.Name, out var assembly) ? assembly : this.frameworkResolver.Resolve(name);
        }

        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            return this.assemblies.TryGetValue(name.Name, out var assembly) ? assembly : this.frameworkResolver.Resolve(name, parameters);
        }

        public void Dispose()
        {
            foreach (var assembly in this.assemblies.Values)
            {
                assembly.Dispose();
            }

            this.frameworkResolver.Dispose();
        }
    }
}
