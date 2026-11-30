// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CompilationInputsFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Development.IntegrationTests;

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// Tests reading how the compiler was run from the debug information of an assembly, and finding the assemblies it was compiled against by the ids of their modules.
/// </summary>
public class CompilationInputsFixture
{
    private static readonly string[] RuntimeDirectories = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(x => Path.GetDirectoryName(x)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void Read_When_AssemblyIsCompiled_Then_InputsShouldBeHowTheCompilerWasRun(bool isEmbedded)
    {
        const string Source = "namespace Shop; public class Order { }";
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true, checkOverflow: true);
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp12).WithPreprocessorSymbols("RELEASE", "NET10_0");
        var syntaxTree = CSharpSyntaxTree.ParseText(SourceText.From(Source, Encoding.UTF8), parseOptions, "/_/Source/Shop/Order.cs");
        var compilation = CSharpCompilation.Create("Shop", [syntaxTree], FrameworkReferences, options);
        using var assemblyStream = new MemoryStream();
        using var symbolsStream = new MemoryStream();
        var embeddedText = EmbeddedText.FromSource(syntaxTree.FilePath, syntaxTree.GetText());
        compilation.Emit(assemblyStream, isEmbedded ? null : symbolsStream, options: new EmitOptions(debugInformationFormat: isEmbedded ? DebugInformationFormat.Embedded : DebugInformationFormat.PortablePdb), embeddedTexts: [embeddedText]).Success.Should().BeTrue();
        symbolsStream.Position = 0;

        var result = isEmbedded ? CompilationInputs.ReadEmbedded(ImmutableArray.Create(assemblyStream.ToArray())) : CompilationInputs.Read(symbolsStream);

        result.CanCompile.Should().BeTrue();
        result.Documents.Should().Equal("/_/Source/Shop/Order.cs");
        result.EmbeddedTexts.Should().ContainKey("/_/Source/Shop/Order.cs").WhoseValue.Should().Be(Source);
        result.References.Should().HaveCount(FrameworkReferences.Length);
        var compilationOptions = result.GetCompilationOptions();
        compilationOptions.NullableContextOptions.Should().Be(NullableContextOptions.Enable);
        compilationOptions.AllowUnsafe.Should().BeTrue();
        compilationOptions.CheckOverflow.Should().BeTrue();
        compilationOptions.OutputKind.Should().Be(OutputKind.DynamicallyLinkedLibrary);
        result.GetParseOptions().LanguageVersion.Should().Be(LanguageVersion.CSharp12);
        result.GetParseOptions().PreprocessorSymbolNames.Should().Equal("RELEASE", "NET10_0");
        var repository = Path.Combine(Path.GetTempPath(), "repository") + Path.DirectorySeparatorChar;
        var mapped = result.Map([SourceRoot.ForRepository(repository)]);
        mapped.Documents.Single().Should().StartWith(repository).And.EndWith("Order.cs");
        mapped.EmbeddedTexts.Keys.Should().Equal(mapped.Documents);
    }

    [Test]
    public void Resolve_When_FilesOfTheNameAreFromOtherBuilds_Then_OnlyTheOneWhoseModuleHasTheIdShouldBeFound()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CompilationInputsFixture-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var first = Write(root, "first", "public class Order { }");
            var second = Write(root, "second", "public class Order { public int Number; }");
            var resolver = new ReferenceResolver([root]);

            resolver.Resolve(new CompiledReference("Shop.dll", [], true, false, 0, 0, GetModuleVersionId(second))).Should().Be(second);
            resolver.Resolve(new CompiledReference("Shop.dll", [], true, false, 0, 0, GetModuleVersionId(first))).Should().Be(first);
            resolver.Resolve(new CompiledReference("Shop.dll", [], true, false, 0, 0, Guid.NewGuid())).Should().BeNull();
            resolver.Resolve(new CompiledReference("Other.dll", [], true, false, 0, 0, GetModuleVersionId(first))).Should().BeNull();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ForProject_When_TheRestoreDownloadedATargetingPack_Then_ItAndTheInstallationOfTheBuildShouldBeLookedIn(bool isInArtifacts)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CompilationInputsFixture-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var packages = Directory.CreateDirectory(Path.Combine(root, "packages")).FullName;
            var targetingPack = Directory.CreateDirectory(Path.Combine(packages, "microsoft.netcore.app.ref", "8.0.20")).FullName;
            var library = Directory.CreateDirectory(Path.Combine(packages, "money", "1.0.0")).FullName;
            var sdkPacks = Directory.CreateDirectory(Path.Combine(root, "dotnet", "packs")).FullName;
            var graphPath = Path.Combine(root, "dotnet", "sdk", "8.0.400", "RuntimeIdentifierGraph.json");
            var projectFilePath = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "repository", "Shop")).FullName, "Shop.csproj");
            var assetsDirectory = isInArtifacts ? Path.Combine(root, "repository", "artifacts", "obj", "Shop") : Path.Combine(root, "repository", "Shop", "obj");
            Directory.CreateDirectory(assetsDirectory);
            var assets = $$"""
                {
                  "libraries": { "Money/1.0.0": { "type": "package", "path": "money/1.0.0" } },
                  "packageFolders": { "{{packages.Replace("\\", "\\\\")}}": {} },
                  "project": { "frameworks": { "net8.0": {
                    "downloadDependencies": [ { "name": "Microsoft.NETCore.App.Ref", "version": "[8.0.20, 8.0.20]" } ],
                    "runtimeIdentifierGraphPath": "{{graphPath.Replace("\\", "\\\\")}}" } } }
                }
                """;
            File.WriteAllText(Path.Combine(assetsDirectory, "project.assets.json"), assets);

            var resolver = ReferenceResolver.ForProject(projectFilePath, repositoryPath: Path.Combine(root, "repository"));

            resolver.Directories.Should().Contain([targetingPack, library, sdkPacks]);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ForProject_When_TheBuildPutsItsOutputInArtifactsAboveTheProject_Then_TheProjectAndTheProjectsItReferencesShouldBeLookedIn()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CompilationInputsFixture-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var repository = Path.Combine(root, "repository");
            var projectFilePath = Path.Combine(Directory.CreateDirectory(Path.Combine(repository, "Source", "Shop")).FullName, "Shop.csproj");
            Directory.CreateDirectory(Path.Combine(repository, "Source", "Core"));
            var artifacts = Path.Combine(repository, "Source", "artifacts");
            var assetsDirectory = Directory.CreateDirectory(Path.Combine(artifacts, "obj", "Shop")).FullName;
            var referencedObj = Directory.CreateDirectory(Path.Combine(artifacts, "obj", "Contoso.Core")).FullName;
            var staleAssetsDirectory = Directory.CreateDirectory(Path.Combine(repository, "Source", "Shop", "obj")).FullName;
            var stalePackage = Directory.CreateDirectory(Path.Combine(root, "packages", "stale", "1.0.0")).FullName;
            File.WriteAllText(Path.Combine(staleAssetsDirectory, "project.assets.json"), $$"""{ "libraries": { "Stale/1.0.0": { "type": "package", "path": "stale/1.0.0" } }, "packageFolders": { "{{Path.Combine(root, "packages").Replace("\\", "\\\\")}}": {} } }""");
            File.SetLastWriteTimeUtc(Path.Combine(staleAssetsDirectory, "project.assets.json"), DateTime.UtcNow.AddDays(-1));
            File.WriteAllText(Path.Combine(assetsDirectory, "project.assets.json"), """{ "libraries": { "Contoso.Core/1.0.0": { "type": "project", "path": "../Core/Contoso.Core.csproj" } } }""");

            var resolver = ReferenceResolver.ForProject(projectFilePath, repositoryPath: repository);

            resolver.Directories.Should().Contain([assetsDirectory, referencedObj]).And.NotContain(stalePackage);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void Resolve_When_AnAssemblyWasBuiltAfterAnotherResolverLookedInItsDirectory_Then_ItShouldBeFound()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CompilationInputsFixture-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var first = Write(root, "bin", "public class Order { }");
            new ReferenceResolver([root]).Resolve(new CompiledReference("Shop.dll", [], true, false, 0, 0, GetModuleVersionId(first))).Should().Be(first);
            File.Delete(first);
            var second = Write(root, "bin", "public class Order { public int Number; }");

            new ReferenceResolver([root]).Resolve(new CompiledReference("Shop.dll", [], true, false, 0, 0, GetModuleVersionId(second))).Should().Be(second);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void Resolve_When_TheReferenceIsAnExecutable_Then_ItShouldBeFound()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CompilationInputsFixture-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var path = Write(root, "tool", "public class Program { public static void Main() { } }", "Shop.exe", OutputKind.ConsoleApplication);

            new ReferenceResolver([root]).Resolve(new CompiledReference("Shop.exe", [], true, false, 0, 0, GetModuleVersionId(path))).Should().Be(path);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void Resolve_When_AssemblyWasCompiledAgainstTheRuntime_Then_EveryReferenceShouldBeFound()
    {
        var compilation = CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText("public class Order { }")], FrameworkReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assemblyStream = new MemoryStream();
        using var symbolsStream = new MemoryStream();
        compilation.Emit(assemblyStream, symbolsStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb)).Success.Should().BeTrue();
        symbolsStream.Position = 0;
        var inputs = CompilationInputs.Read(symbolsStream);
        var resolver = new ReferenceResolver(RuntimeDirectories);

        inputs.References.Where(x => resolver.Resolve(x) == null).Select(x => x.FileName).Should().BeEmpty();
    }

    private static string Write(string root, string directoryName, string source, string fileName = "Shop.dll", OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, directoryName)).FullName;
        var path = Path.Combine(directory, fileName);
        var compilation = CSharpCompilation.Create("Shop", [CSharpSyntaxTree.ParseText(source)], FrameworkReferences, new CSharpCompilationOptions(outputKind));
        using (var stream = File.Create(path))
        {
            compilation.Emit(stream).Success.Should().BeTrue();
        }

        return path;
    }

    private static Guid GetModuleVersionId(string path)
    {
        using var stream = File.OpenRead(path);
        using var peReader = new System.Reflection.PortableExecutable.PEReader(stream);
        var reader = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(peReader);
        return reader.GetGuid(reader.GetModuleDefinition().Mvid);
    }
}
