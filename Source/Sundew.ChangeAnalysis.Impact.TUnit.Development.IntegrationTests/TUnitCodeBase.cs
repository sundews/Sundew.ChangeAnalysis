// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitCodeBase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

/// <summary>
/// Builds a code base from sources that are kept in memory: each project is compiled against the framework the tests run on, TUnit and the projects it references.
/// It also creates the changes that lead to the code base, from what a file was before.
/// </summary>
internal sealed class TUnitCodeBase
{
    /// <summary>
    /// The name of the project of a code base that consists of a single project.
    /// </summary>
    public const string TestsName = "Shop.Tests";

    /// <summary>
    /// The name of the file of a code base that consists of a single file.
    /// </summary>
    public const string TestsFileName = "Tests.cs";

    private const string TrustedPlatformAssemblies = "TRUSTED_PLATFORM_ASSEMBLIES";
    private const string CommonFileName = "Common.g.cs";
    private const string CommonSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading.Tasks;
        """;

    private const string TUnitUsings = """
        global using TUnit.Core;
        global using TUnit.Core.Interfaces;
        """;

    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        ((string)AppContext.GetData(TrustedPlatformAssemblies)!).Split(Path.PathSeparator)
        .Where(x => !Path.GetFileName(x).StartsWith("TUnit", StringComparison.Ordinal) && !Path.GetFileName(x).StartsWith("Sundew", StringComparison.Ordinal))
        .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x))
        .ToImmutableArray();

    private static readonly MetadataReference TUnitReference = MetadataReference.CreateFromFile(typeof(global::TUnit.Core.TestAttribute).Assembly.Location);

    private readonly List<CodeProject> projects = new();

    /// <summary>
    /// Gets the directory the projects are in. Nothing is written to it.
    /// </summary>
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Impact.TUnit.Tests");

    public CodeBase CodeBase => new(this.projects.ToArray());

    /// <summary>
    /// Creates a code base that consists of a test project with a single file.
    /// </summary>
    /// <param name="source">The source of the file.</param>
    /// <returns>The code base.</returns>
    public static TUnitCodeBase Create(string source)
    {
        return new TUnitCodeBase().AddProject(TestsName, [], true, (TestsFileName, source));
    }

    /// <summary>
    /// Analyzes which tests of a code base that consists of a single file are impacted by a change of that file.
    /// </summary>
    /// <param name="source">The source of the file as it is now.</param>
    /// <param name="was">The text the file contained before the change.</param>
    /// <param name="now">The text the file contains instead since the change.</param>
    /// <returns>The result of the analysis.</returns>
    public static ImpactAnalysisResult Analyze(string source, string was, string now)
    {
        var codeBase = Create(source);
        return codeBase.Analyze(codeBase.Modified(TestsName, TestsFileName, was, now));
    }

    public static string GetPath(string projectName, string fileName)
    {
        return Path.Combine(Root, projectName, fileName);
    }

    /// <summary>
    /// Adds a project.
    /// </summary>
    /// <param name="name">The name of the project, which also is the name of its assembly.</param>
    /// <param name="references">The names of the projects that the project references, which have been added before.</param>
    /// <param name="referencesTUnit">A value indicating whether the project references TUnit.</param>
    /// <param name="files">The names and the sources of the files of the project.</param>
    /// <returns>This code base.</returns>
    public TUnitCodeBase AddProject(string name, string[] references, bool referencesTUnit, params (string FileName, string Source)[] files)
    {
        // The line endings of the sources are those of the files of the tests, which depend on how they were checked out.
        var commonSource = referencesTUnit ? CommonSource + Environment.NewLine + TUnitUsings : CommonSource;
        var syntaxTrees = files.Append((FileName: CommonFileName, Source: commonSource))
            .Select(x => CSharpSyntaxTree.ParseText(x.Source.ReplaceLineEndings(), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), GetPath(name, x.FileName)));
        var projectReferences = references.Select(x => this.projects.Last(project => project.Name == x).Compilation.ToMetadataReference());
        var compilation = CSharpCompilation.Create(
            name,
            syntaxTrees,
            FrameworkReferences.Concat(projectReferences).Concat(referencesTUnit ? [TUnitReference] : []),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"The project {name} does not compile:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
        }

        this.projects.Add(new CodeProject(name, GetPath(name, name + ".csproj"), compilation));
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
        var path = GetPath(projectName, fileName);
        var text = this.projects.Last(x => x.Name == projectName).Compilation.SyntaxTrees.Single(x => x.FilePath == path).ToString();
        now = now.ReplaceLineEndings();
        if (!text.Contains(now, StringComparison.Ordinal))
        {
            throw new ArgumentException($"The file {fileName} does not contain: {now}", nameof(now));
        }

        return new ModifiedFile(path, text.Replace(now, was.ReplaceLineEndings(), StringComparison.Ordinal));
    }

    /// <summary>
    /// Analyzes which TUnit tests of the code base are impacted by the specified changes.
    /// </summary>
    /// <param name="fileChanges">The file changes.</param>
    /// <returns>The result of the analysis.</returns>
    public ImpactAnalysisResult Analyze(params FileChange[] fileChanges)
    {
        return IndexedAnalysis.Analyze(new ChangeSet(fileChanges), this.CodeBase, new TUnitEntryPointProvider(), new TUnitAssemblyEntryPointProvider());
    }
}
