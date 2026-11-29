// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestCodeBase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Builds a code base from sources that are kept in memory: each project is compiled against the framework the tests run on and the projects it references.
/// It also creates the changes that lead to the code base, from what a file was before.
/// </summary>
internal sealed class TestCodeBase
{
    /// <summary>
    /// The name of the project of a code base that consists of a single project.
    /// </summary>
    public const string AppName = "App";

    /// <summary>
    /// The name of the file of a code base that consists of a single file.
    /// </summary>
    public const string AppFileName = "App.cs";

    private const string TrustedPlatformAssemblies = "TRUSTED_PLATFORM_ASSEMBLIES";
    private const string CommonFileName = "Common.g.cs";
    private const string CommonSource = """
        global using System;
        global using System.Collections;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading.Tasks;

        [AttributeUsage(AttributeTargets.Method)]
        internal sealed class EntryPointAttribute : Attribute;
        """;

    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        ((string)AppContext.GetData(TrustedPlatformAssemblies)!).Split(Path.PathSeparator).Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    private readonly List<CodeProject> projects = new();
    private readonly CSharpParseOptions parseOptions;

    public TestCodeBase(params string[] preprocessorSymbols)
    {
        this.parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithPreprocessorSymbols(preprocessorSymbols);
    }

    /// <summary>
    /// Gets the directory the projects are in. Nothing is written to it.
    /// </summary>
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Impact.Tests");

    public CodeBase CodeBase => new(this.projects.ToArray());

    /// <summary>
    /// Creates a code base that consists of the project App with the file App.cs.
    /// </summary>
    /// <param name="source">The source of the file.</param>
    /// <returns>The code base.</returns>
    public static TestCodeBase Create(string source)
    {
        return new TestCodeBase().AddProject(AppName, (AppFileName, source));
    }

    /// <summary>
    /// Analyzes which entry points of a code base that consists of a single file are impacted by a change of that file.
    /// </summary>
    /// <param name="source">The source of the file as it is now.</param>
    /// <param name="was">The text the file contained before the change.</param>
    /// <param name="now">The text the file contains instead since the change.</param>
    /// <param name="fromAssemblies">What the analysis of the assemblies gives, when that is not what the analysis of the compilations gives.</param>
    /// <returns>The result of the analysis.</returns>
    public static ImpactAnalysisResult Analyze(string source, string was, string now, FromAssemblies? fromAssemblies = null)
    {
        var codeBase = Create(source);
        return codeBase.Analyze(fromAssemblies, codeBase.Modified(AppName, AppFileName, was, now));
    }

    public static string GetPath(string projectName, string fileName)
    {
        return Path.Combine(Root, projectName, fileName);
    }

    public static string GetProjectFilePath(string projectName)
    {
        return GetPath(projectName, projectName + ".csproj");
    }

    /// <summary>
    /// Adds a project that references no other project of the code base.
    /// </summary>
    /// <param name="name">The name of the project, which also is the name of its assembly.</param>
    /// <param name="files">The names and the sources of the files of the project.</param>
    /// <returns>This code base.</returns>
    public TestCodeBase AddProject(string name, params (string FileName, string Source)[] files)
    {
        return this.AddProject(name, [], files);
    }

    /// <summary>
    /// Adds a project.
    /// </summary>
    /// <param name="name">The name of the project, which also is the name of its assembly.</param>
    /// <param name="references">The names of the projects that the project references, which have been added before.</param>
    /// <param name="files">The names and the sources of the files of the project.</param>
    /// <returns>This code base.</returns>
    public TestCodeBase AddProject(string name, string[] references, params (string FileName, string Source)[] files)
    {
        // The line endings of the sources are those of the files of the tests, which depend on how they were checked out.
        var syntaxTrees = files.Append((FileName: CommonFileName, Source: CommonSource))
            .Select(x => CSharpSyntaxTree.ParseText(x.Source.ReplaceLineEndings(), this.parseOptions, GetPath(name, x.FileName)))
            .ToArray();
        var projectReferences = references.Select(x => this.projects.Last(project => project.Name == x).Compilation.ToMetadataReference());
        var hasTopLevelStatements = syntaxTrees.Any(x => x.GetCompilationUnitRoot().Members.Any(member => member is GlobalStatementSyntax));
        var compilation = CSharpCompilation.Create(
            name,
            syntaxTrees,
            FrameworkReferences.Concat(projectReferences),
            new CSharpCompilationOptions(hasTopLevelStatements ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"The project {name} does not compile:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
        }

        this.projects.Add(new CodeProject(name, GetProjectFilePath(name), compilation));
        return this;
    }

    /// <summary>
    /// Creates the change of a file that the code base contains: what the file is now is the result of replacing a part of it.
    /// </summary>
    /// <param name="projectName">The name of the project.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="was">The text the file contained before the change.</param>
    /// <param name="now">The text the file contains instead since the change.</param>
    /// <returns>The file change.</returns>
    public FileChange Modified(string projectName, string fileName, string was, string now)
    {
        var text = this.GetText(projectName, fileName);
        now = now.ReplaceLineEndings();
        if (!text.Contains(now, StringComparison.Ordinal))
        {
            throw new ArgumentException($"The file {fileName} does not contain: {now}", nameof(now));
        }

        return new ModifiedFile(GetPath(projectName, fileName), text.Replace(now, was.ReplaceLineEndings(), StringComparison.Ordinal));
    }

    public string GetText(string projectName, string fileName)
    {
        var path = GetPath(projectName, fileName);
        return this.projects.Last(x => x.Name == projectName).Compilation.SyntaxTrees.Single(x => x.FilePath == path).ToString();
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes.
    /// </summary>
    /// <param name="fileChanges">The file changes.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult Analyze(params FileChange[] fileChanges)
    {
        FromAssemblies? fromAssemblies = null;
        return this.Analyze(fromAssemblies, fileChanges);
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes.
    /// </summary>
    /// <param name="fromAssemblies">What the analysis of the assemblies gives, when that is not what the analysis of the compilations gives.</param>
    /// <param name="fileChanges">The file changes.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult Analyze(FromAssemblies? fromAssemblies, params FileChange[] fileChanges)
    {
        return IndexedAnalysis.Analyze(new ChangeSet(fileChanges), this.CodeBase, new TestEntryPointProvider(), new TestAssemblyEntryPointProvider(), fromAssemblies);
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes, when an entry point depends on the type that declares it.
    /// </summary>
    /// <param name="fileChanges">The file changes.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult AnalyzeWithTypeDependency(params FileChange[] fileChanges)
    {
        FromAssemblies? fromAssemblies = null;
        return this.AnalyzeWithTypeDependency(fromAssemblies, fileChanges);
    }

    /// <summary>
    /// Analyzes which entry points of the code base are impacted by the specified changes, when an entry point depends on the type that declares it.
    /// </summary>
    /// <param name="fromAssemblies">What the analysis of the assemblies gives, when that is not what the analysis of the compilations gives.</param>
    /// <param name="fileChanges">The file changes.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult AnalyzeWithTypeDependency(FromAssemblies? fromAssemblies, params FileChange[] fileChanges)
    {
        return IndexedAnalysis.Analyze(new ChangeSet(fileChanges), this.CodeBase, new TestEntryPointProvider(true), new TestAssemblyEntryPointProvider(true), fromAssemblies);
    }
}
