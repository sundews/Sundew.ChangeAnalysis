// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildOutputFixture.cs" company="Sundews">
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
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// Tests reading what the debug information of an assembly tells, and finding the projects of a build output.
/// </summary>
public class BuildOutputFixture
{
    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ReadEmbedded_When_AssemblyIsCompiled_Then_DebugInformationShouldBeThereOnlyWhenItIsEmbedded(bool isEmbedded)
    {
        var image = Compile("/_/Source/Shop/Order.cs", isEmbedded, "14.0", ["RELEASE", "NET10_0"]);

        var result = DebugInformation.ReadEmbedded(image);

        if (!isEmbedded)
        {
            result.Should().Be(DebugInformation.None);
            return;
        }

        result.Documents.Should().Equal("/_/Source/Shop/Order.cs");
        result.LanguageVersion.Should().Be("14.0");
        result.PreprocessorSymbols.Should().Equal("RELEASE", "NET10_0");
    }

    [Test]
    public void GetParseOptions_When_DebugInformationHasTheOptions_Then_TheyShouldBeTheOnesTheFilesWereParsedWith()
    {
        var debugInformation = new DebugInformation(["a.cs"], ImmutableDictionary<string, string>.Empty, "12.0", ["DEBUG"]);

        var result = debugInformation.GetParseOptions();

        result.LanguageVersion.Should().Be(LanguageVersion.CSharp12);
        result.PreprocessorSymbolNames.Should().Equal("DEBUG");
        DebugInformation.None.GetParseOptions().SpecifiedLanguageVersion.Should().Be(LanguageVersion.Preview);
    }

    [Test]
    public void Map_When_PathsStartWithTheMappedRoot_Then_TheyShouldBeInTheDirectoryOfTheRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "repository");
        var debugInformation = new DebugInformation(["/_/Source/Order.cs", "/other/Generated.cs"], ImmutableDictionary<string, string>.Empty.Add("/_/obj/Generated.g.cs", "/_/obj/Generated.g.cs"), null, []);

        var result = debugInformation.Map([SourceRoot.ForRepository(root)]);

        result.Documents.Should().Equal(Path.Combine(root, "Source", "Order.cs"), "/other/Generated.cs");
        result.EmbeddedDocuments.Should().ContainKey(Path.Combine(root, "obj", "Generated.g.cs")).WhoseValue.Should().Be("/_/obj/Generated.g.cs");
    }

    [Test]
    public void FindProjectFile_When_RepositoryHasTheProjectOnce_Then_ItShouldBeFoundOutsideTheOutputOfBuilds()
    {
        var root = Directory.CreateTempSubdirectory("sca-build-output-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            var projectFile = Write(root, "Source/Shop/Shop.csproj");
            Write(root, "Source/Shop/bin/Debug/Shop.csproj");
            Write(root, "Source/Billing/Billing.csproj");
            Write(root, "Source/Copies/A/Billing.csproj");

            BuildOutputReader.FindProjectFile(Path.Combine(root, "Source", "Shop", "bin", "Debug"), "Shop").Should().Be(projectFile);
            BuildOutputReader.FindProjectFile(root, "Billing").Should().BeNull("there is more than one project file of that name");
            BuildOutputReader.FindProjectFile(root, "Missing").Should().BeNull();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void FindProjects_When_AssemblyNamesSourceFilesThatExist_Then_ItShouldBeAProjectWithKnownSourceFiles()
    {
        var root = Directory.CreateTempSubdirectory("sca-build-output-").FullName;
        try
        {
            var sourcePath = Write(root, "Shop/Order.cs");
            var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
            File.WriteAllBytes(Path.Combine(output, "Shop.dll"), Compile(sourcePath, true, null, []).ToArray());
            File.WriteAllBytes(Path.Combine(output, "Package.dll"), Compile("/build/Package/Package.cs", true, null, [], "Package").ToArray());

            var result = BuildOutputReader.FindProjects(output, []);

            var project = result.Projects.Should().ContainSingle().Subject;
            project.AssemblyName.Should().Be("Shop");
            project.SourceFiles.Should().Be(SourceFilesStatus.Known);
            project.DebugInformation.Documents.Should().Equal(sourcePath);
            result.RootAssemblyName.Should().BeNull();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void GetProjects_When_AProjectHasNoAssemblyOrNoDebugInformation_Then_ItsStatusShouldSaySo()
    {
        var root = Directory.CreateTempSubdirectory("sca-build-output-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(root, "Shop.dll"), Compile("/build/Shop/Order.cs", false, null, []).ToArray());

            var result = BuildOutputReader.GetProjects(root, [("Shop", null), ("Billing", "Billing.csproj"), ("Shop", "Other.csproj")], []);

            result.Projects.Select(x => (x.AssemblyName, x.ProjectFilePath, x.SourceFiles)).Should().Equal(("Shop", null, SourceFilesStatus.NoDebugInformation), ("Billing", "Billing.csproj", SourceFilesStatus.NoAssembly));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string Write(string root, string relativePath)
    {
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, path.EndsWith(".cs", StringComparison.Ordinal) ? "namespace Shop; public class Order { public void Send() { } }" : "<Project />");
        return path;
    }

    private static ImmutableArray<byte> Compile(string path, bool isEmbedded, string? languageVersion, string[] preprocessorSymbols, string assemblyName = "Shop")
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(languageVersion == null ? LanguageVersion.Preview : LanguageVersion.CSharp14).WithPreprocessorSymbols(preprocessorSymbols);
        var syntaxTree = CSharpSyntaxTree.ParseText("namespace Shop; public class Order { public void Send() { } }", parseOptions, path, Encoding.UTF8);
        var compilation = CSharpCompilation.Create(assemblyName, [syntaxTree], FrameworkReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = isEmbedded ? compilation.Emit(stream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded)) : compilation.Emit(stream);
        result.Success.Should().BeTrue();
        return [.. stream.ToArray()];
    }
}
