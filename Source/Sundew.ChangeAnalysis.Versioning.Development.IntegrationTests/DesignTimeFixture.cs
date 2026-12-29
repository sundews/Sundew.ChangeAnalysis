// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using AwesomeAssertions;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Versioning.DesignTime;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Tests what the prediction does with the compiler arguments that MSBuild gives: the compile in memory, the packages that get the assemblies, and the check of the restore.
/// </summary>
public class DesignTimeFixture
{
    private const string NamesGenerator = """
        namespace Shop.Generators;

        using Microsoft.CodeAnalysis;

        [Generator]
        public sealed class NamesGenerator : IIncrementalGenerator
        {
            public void Initialize(IncrementalGeneratorInitializationContext context)
            {
                var prefix = context.AnalyzerConfigOptionsProvider.Select((x, _) => x.GlobalOptions.TryGetValue("build_property.ShopPrefix", out var value) ? value : "None");
                var names = context.AdditionalTextsProvider.Select((x, cancellationToken) => x.GetText(cancellationToken)!.ToString().Trim());
                context.RegisterSourceOutput(names.Combine(prefix), (output, pair) => output.AddSource(pair.Left + ".g.cs", "namespace Shop { public class " + pair.Right + pair.Left + " { } }"));
            }
        }
        """;

    private static readonly string RuntimeReference = typeof(object).Assembly.Location;
    private static readonly string ProjectPath = Path.Combine(Path.GetTempPath(), "Shop", "Shop.csproj");

    [Test]
    public async Task CompileAsync_When_TheArgumentsAreValid_Then_TheAssemblyShouldHaveThePublicApi()
    {
        using var directory = new TemporaryDirectory();
        var unit = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n}\n");

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        var predicted = result.Single().Should().BeOfType<UnitApi.Predicted>().Subject;
        GetPublicTypes(predicted.Image).Should().Equal("Shop.Order");
    }

    [Test]
    public async Task CompileAsync_When_TheSourceHasErrors_Then_TheUnitShouldNotBePredictedWithTheErrors()
    {
        using var directory = new TemporaryDirectory();
        var unit = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order\n{\n    public Missing Count() => null;\n}\n");

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("CS0246").And.Contain("Missing");
    }

    [Test]
    public async Task CompileAsync_When_AReferencedFileDoesNotExist_Then_TheUnitShouldNotBePredicted()
    {
        using var directory = new TemporaryDirectory();
        var unit = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n", Path.Combine(directory.Path, "Missing.dll"));

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("Missing.dll");
    }

    [Test]
    public async Task CompileAsync_When_AProjectReferencesAnotherThatIsNotBuilt_Then_TheOtherShouldBeCompiledInItsPlace()
    {
        using var directory = new TemporaryDirectory();
        var core = WriteUnit(directory, "Shop.Core", "namespace Shop.Core;\n\npublic class Money { }\n");
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new();\n}\n", core.TargetRefPath!);

        var result = await DesignTimeCompiler.CompileAsync([core, shop], [shop]);

        File.Exists(core.TargetRefPath).Should().BeFalse();
        var predicted = result.Single().Should().BeOfType<UnitApi.Predicted>().Subject;
        GetPublicTypes(predicted.Image).Should().Equal("Shop.Order");
    }

    [Test]
    public async Task CompileAsync_When_AReferencedProjectHasErrorsInWhatTheProjectUses_Then_OnlyTheReferencedProjectShouldNotBePredicted()
    {
        using var directory = new TemporaryDirectory();
        var core = WriteUnit(directory, "Shop.Core", "namespace Shop.Core;\n\npublic class Money\n{\n    public Missing Amount => null;\n}\n");
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new();\n}\n", core.TargetRefPath!);

        var result = await DesignTimeCompiler.CompileAsync([core, shop], [core, shop]);

        // The API of Shop has no error in it, since the type that it uses is declared, so it is compared, and the build would tell about Shop.Core.
        result[0].Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("CS0246");
        result[1].Should().BeOfType<UnitApi.Predicted>();
    }

    [Test]
    public async Task CompileAsync_When_AProjectReferencesAnotherThatIsNotBuilt_Then_TheMetadataOfTheOtherShouldGoWithItsAssembly()
    {
        using var directory = new TemporaryDirectory();
        var money = WriteUnit(directory, "Shop.Money", "namespace Shop.Money;\n\npublic class Amount { }\n");
        var core = WriteUnit(directory, "Shop.Core", "namespace Shop.Core;\n\npublic class Price\n{\n    public Shop.Money.Amount Amount => new();\n}\n", money.TargetRefPath!);
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order : Shop.Core.Price { }\n", core.TargetRefPath!);

        var result = await DesignTimeCompiler.CompileAsync([money, core, shop], [shop]);

        // The comparison reads the types that the API uses from them, such as the base type of Order, and the types that their API uses in turn.
        var predicted = result.Single().Should().BeOfType<UnitApi.Predicted>().Subject;
        predicted.References.Select(x => x.Name).Should().BeEquivalentTo("Shop.Core", "Shop.Money");
        GetPublicTypes(predicted.References.Single(x => x.Name == "Shop.Core").Image).Should().Equal("Shop.Core.Price");
    }

    [Test]
    public async Task CompileAsync_When_TheProjectIsNotCSharp_Then_TheUnitShouldNotBePredicted()
    {
        var unit = new DesignTimeUnit(Path.ChangeExtension(ProjectPath, ".vbproj"), Path.GetDirectoryName(ProjectPath)!, "net10.0", "Shop", "Shop.dll", null, []) { Language = "VB" };

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Be("it is a VB project, and only C# projects are compiled");
    }

    [Test]
    public async Task CompileAsync_When_AProjectReferencesOneThatIsNotCSharp_Then_TheUnitShouldNotBePredicted()
    {
        using var directory = new TemporaryDirectory();
        var basket = WriteUnit(directory, "Shop.Basket", string.Empty) with { Language = "F#", CommandLineArguments = ValueArray<string>.Empty };
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n", basket.TargetRefPath!);

        var result = await DesignTimeCompiler.CompileAsync([basket, shop], [shop]);

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("it references Shop.Basket.csproj (net10.0), which could not be compiled: it is a F# project");
    }

    [Test]
    public async Task CompileAsync_When_MSBuildGaveNoCompilerArguments_Then_TheUnitShouldNotBePredicted()
    {
        var unit = Unit("net10.0");

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("MSBuild gave no compiler arguments");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CompileAsync_When_TheXamlTypeHelperIsKeptOrNot_Then_TheAssemblyShouldHaveItOrNot(bool keepsXamlTypeHelper)
    {
        using var directory = new TemporaryDirectory();
        var unit = WithFile(WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n"), XamlTypeHelper.FileName, "namespace XamlGeneratedNamespace\n{\n    public sealed class GeneratedInternalTypeHelper { }\n}\n");

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit], _ => keepsXamlTypeHelper);

        // A design-time build of WPF generates it more often than a build does.
        var predicted = result.Single().Should().BeOfType<UnitApi.Predicted>().Subject;
        GetPublicTypes(predicted.Image).Should().BeEquivalentTo(keepsXamlTypeHelper ? ["Shop.Order", "XamlGeneratedNamespace.GeneratedInternalTypeHelper"] : ["Shop.Order"]);
        XamlTypeHelper.IsIn(predicted.Image).Should().Be(keepsXamlTypeHelper);
    }

    [Test]
    public async Task CompileAsync_When_AnAnalyzerFileHasAGenerator_Then_ItShouldRunWithTheAdditionalFilesAndTheBuildProperties()
    {
        using var directory = new TemporaryDirectory();
        var analyzerPath = Path.Combine(directory.Create("analyzers"), "Shop.Generators.dll");
        File.WriteAllBytes(analyzerPath, CompileLibrary("Shop.Generators", NamesGenerator, typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location));
        var unit = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n");
        File.WriteAllText(Path.Combine(unit.ProjectDirectory, "names.txt"), "Basket\n");
        File.WriteAllText(Path.Combine(unit.ProjectDirectory, "Shop.GeneratedMSBuildEditorConfig.editorconfig"), "is_global = true\nbuild_property.ShopPrefix = Customer\n");
        unit = unit with { CommandLineArguments = unit.CommandLineArguments.Concat([$"/analyzer:{analyzerPath}", "/additionalfile:names.txt", "/analyzerconfig:Shop.GeneratedMSBuildEditorConfig.editorconfig"]).ToValueArray() };

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        // The generator is loaded from its file, as one from a package is, and sees the files and the properties that the build gives it, with paths relative to the project.
        var predicted = result.Single().Should().BeOfType<UnitApi.Predicted>().Subject;
        GetPublicTypes(predicted.Image).Should().BeEquivalentTo("Shop.Order", "Shop.CustomerBasket");
        predicted.Generators.Should().Equal("Shop.Generators.NamesGenerator");
    }

    [Test]
    [Arguments(-1, false)]
    [Arguments(0, true)]
    [Arguments(1, true)]
    public async Task CompileAsync_When_TheCompilerOfTheBuildIsKnown_Then_AGeneratorThatWasBuiltForANewerOneShouldNotRun(int majorDifference, bool runs)
    {
        using var directory = new TemporaryDirectory();
        var analyzerPath = Path.Combine(directory.Create("analyzers"), "Shop.Generators.dll");
        File.WriteAllBytes(analyzerPath, CompileLibrary("Shop.Generators", NamesGenerator, typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location));
        var compilerVersion = typeof(Microsoft.CodeAnalysis.Compilation).Assembly.GetName().Version!;
        var buildCompilerVersion = new Version(compilerVersion.Major + majorDifference, compilerVersion.Minor, 0, 0);
        var core = WriteUnit(directory, "Shop.Core", "namespace Shop.Core;\n\npublic class Money { }\n");
        core = core with { CommandLineArguments = core.CommandLineArguments.Concat([$"/analyzer:{analyzerPath}", "/additionalfile:names.txt"]).ToValueArray(), CompilerVersion = buildCompilerVersion };
        File.WriteAllText(Path.Combine(core.ProjectDirectory, "names.txt"), "Basket\n");
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order : Shop.Core.Money { }\n", core.TargetPath);

        var result = await DesignTimeCompiler.CompileAsync([core, shop], [core, shop]);

        // The compiler of sva could run it, and that of the build skips it with a warning, which a project that references the project has to know as well.
        var predicted = result.Should().AllBeOfType<UnitApi.Predicted>().And.HaveCount(2).And.Subject.Cast<UnitApi.Predicted>().ToList();
        GetPublicTypes(predicted[0].Image).Should().BeEquivalentTo(runs ? ["Shop.Core.Money", "Shop.NoneBasket"] : ["Shop.Core.Money"]);
        predicted[0].Generators.Count.Should().Be(runs ? 1 : 0);
        predicted[0].SkippedGenerators.Count.Should().Be(runs ? 0 : 1);
        predicted[0].SkippedGenerators.Should().OnlyContain(x => x.Contains(analyzerPath) && x.Contains(compilerVersion.ToString()) && x.Contains(buildCompilerVersion.ToString()));
        predicted[1].SkippedGenerators.Should().Equal(predicted[0].SkippedGenerators);
    }

    [Test]
    public async Task CompileAsync_When_TheSourcesNeedAGeneratorThatTheBuildDoesNotRun_Then_TheUnitThatIsNotPredictedShouldTellIt()
    {
        using var directory = new TemporaryDirectory();
        var analyzerPath = Path.Combine(directory.Create("analyzers"), "Shop.Generators.dll");
        File.WriteAllBytes(analyzerPath, CompileLibrary("Shop.Generators", NamesGenerator, typeof(Microsoft.CodeAnalysis.Compilation).Assembly.Location));
        var core = WriteUnit(directory, "Shop.Core", "namespace Shop.Core;\n\npublic class Money\n{\n    public Shop.NoneBasket? Basket => null;\n}\n");
        core = core with { CommandLineArguments = core.CommandLineArguments.Concat([$"/analyzer:{analyzerPath}", "/additionalfile:names.txt"]).ToValueArray(), CompilerVersion = new Version(4, 0, 0, 0) };
        File.WriteAllText(Path.Combine(core.ProjectDirectory, "names.txt"), "Basket\n");

        // Also when the project only has it through a source generator of the repository that needs it.
        var shop = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n");
        shop = shop with { CommandLineArguments = shop.CommandLineArguments.Concat([$"/analyzer:{core.TargetPath}"]).ToValueArray() };

        var result = await DesignTimeCompiler.CompileAsync([core, shop], [core, shop]);

        var notPredicted = result.Should().AllBeOfType<UnitApi.NotPredicted>().And.HaveCount(2).And.Subject.Cast<UnitApi.NotPredicted>().ToList();
        notPredicted[0].Reason.Should().Contain("NoneBasket");
        notPredicted[0].SkippedGenerators.Should().ContainSingle().Which.Should().Contain(analyzerPath).And.Contain("4.0.0.0");
        notPredicted[1].Reason.Should().Contain("could not be compiled");
        notPredicted[1].SkippedGenerators.Should().Equal(notPredicted[0].SkippedGenerators);
    }

    [Test]
    [Arguments(null, false)]
    [Arguments("98.0.0.0", true)]
    [Arguments("99.0.0.0", false)]
    public async Task CompileAsync_When_AGeneratorWasBuiltForANewerCompiler_Then_TheUnitShouldOnlyBePredictedWhenTheBuildDoesNotRunIt(string? buildCompilerVersion, bool isPredicted)
    {
        using var directory = new TemporaryDirectory();

        // The compiler skips such a generator with no more than a warning, and the build of the SDK whose compiler it was built for runs it, so its sources would be missing.
        var newerCompiler = CompileLibrary("Microsoft.CodeAnalysis", "[assembly: System.Reflection.AssemblyVersion(\"99.0.0.0\")]\nnamespace Microsoft.CodeAnalysis\n{\n    [System.AttributeUsage(System.AttributeTargets.Class)]\n    public sealed class GeneratorAttribute : System.Attribute\n    {\n        public GeneratorAttribute() { }\n\n        public GeneratorAttribute(string firstLanguage, params string[] additionalLanguages) { }\n    }\n\n    public interface IIncrementalGenerator { }\n}\n");
        var newerCompilerPath = Path.Combine(directory.Create("compiler"), "Microsoft.CodeAnalysis.dll");
        File.WriteAllBytes(newerCompilerPath, newerCompiler);
        var analyzerPath = Path.Combine(directory.Create("analyzers"), "Shop.Generators.dll");
        File.WriteAllBytes(analyzerPath, CompileLibrary("Shop.Generators", "namespace Shop.Generators;\n\n[Microsoft.CodeAnalysis.Generator]\npublic sealed class NewGenerator : Microsoft.CodeAnalysis.IIncrementalGenerator { }\n", newerCompilerPath));
        var unit = WriteUnit(directory, "Shop", "namespace Shop;\n\npublic class Order { }\n");
        unit = unit with { CommandLineArguments = unit.CommandLineArguments.Concat([$"/analyzer:{analyzerPath}"]).ToValueArray(), CompilerVersion = buildCompilerVersion == null ? null : Version.Parse(buildCompilerVersion) };

        var result = await DesignTimeCompiler.CompileAsync([unit], [unit]);

        if (isPredicted)
        {
            result.Single().Should().BeOfType<UnitApi.Predicted>().Which.SkippedGenerators.Should().ContainSingle().Which.Should().Contain("99.0.0.0").And.Contain("98.0.0.0");
            return;
        }

        result.Single().Should().BeOfType<UnitApi.NotPredicted>().Which.Reason.Should().Contain("ReferencesNewerCompiler").And.Contain("99.0.0.0");
    }

    [Test]
    public void Attach_When_EveryFrameworkWasCompiled_Then_ThePackageShouldHaveTheAssemblies()
    {
        var package = CreateProjectPackage("net8.0", "net10.0");
        var image = ImmutableArray.Create<byte>(1, 2, 3);

        var result = PredictedApi.Attach([package], [Predicted("net8.0", image), Predicted("net10.0", image)]);

        var attached = result.Single();
        attached.Api.Should().BeOfType<PackageApi.Predicted>();
        attached.Frameworks.Select(x => x.Assemblies.Single().Path).Should().Equal("lib/net8.0/Shop.dll", "lib/net10.0/Shop.dll");
    }

    [Test]
    public void Attach_When_AFrameworkCouldNotBeCompiled_Then_ThePackageShouldGetNoAssemblyWithTheReason()
    {
        var package = CreateProjectPackage("net8.0", "net10.0");

        var result = PredictedApi.Attach([package], [Predicted("net8.0", [1]), new UnitApi.NotPredicted(Unit("net10.0"), "CS0246: Missing")]);

        var attached = result.Single();
        attached.Api.Should().BeOfType<PackageApi.NotPredicted>().Which.Reason.Should().Be("the assemblies of Shop could not be compiled from its project: net10.0: CS0246: Missing");
        attached.Frameworks.SelectMany(x => x.Assemblies).Should().BeEmpty();
    }

    [Test]
    public void Attach_When_APackageWasNotMadeFromItsProject_Then_ItShouldNotChange()
    {
        var package = CreateProjectPackage("net10.0") with { Api = new PackageApi.Assemblies() };

        var result = PredictedApi.Attach([package], [Predicted("net10.0", [1])]);

        result.Single().Should().BeSameAs(package);
    }

    [Test]
    public void Check_When_TheProjectHasNoAssetsFile_Then_ItShouldNotBeRestored()
    {
        using var directory = new TemporaryDirectory();
        var project = new DesignTimeProject(ProjectPath, Path.Combine(directory.Path, "project.assets.json"), new[] { Unit("net10.0") }.ToValueArray());

        var result = RestoreCheck.Check(project);

        result.Error.Should().BeOfType<ProjectError.NotRestored>();
    }

    [Test]
    public void Check_When_TheAssetsFileHasTheVersionsOfTheProject_Then_ItShouldPass()
    {
        using var directory = new TemporaryDirectory();
        var project = WriteAssets(directory, "\"Newtonsoft.Json\": { \"target\": \"Package\", \"version\": \"[13.0.3, )\" }", "13.0.3");

        var result = RestoreCheck.Check(project);

        result.IsSuccess.Should().BeTrue();
    }

    [Test]
    public void Check_When_TheAssetsFileHasAnotherVersion_Then_TheRestoreShouldBeOutOfDate()
    {
        using var directory = new TemporaryDirectory();
        var project = WriteAssets(directory, "\"Newtonsoft.Json\": { \"target\": \"Package\", \"version\": \"[12.0.3, )\" }", "13.0.3");

        var result = RestoreCheck.Check(project);

        result.Error.Should().Be(new ProjectError.StaleRestore(ProjectPath, "net10.0", "Newtonsoft.Json", "[13.0.3, )", "[12.0.3, )"));
    }

    [Test]
    public void Check_When_TheAssetsFileDoesNotHaveAPackage_Then_TheRestoreShouldBeOutOfDate()
    {
        using var directory = new TemporaryDirectory();
        var project = WriteAssets(directory, string.Empty, "13.0.3");

        var result = RestoreCheck.Check(project);

        result.Error.Should().Be(new ProjectError.StaleRestore(ProjectPath, "net10.0", "Newtonsoft.Json", "[13.0.3, )", null));
    }

    private static DesignTimeUnit WriteUnit(TemporaryDirectory directory, string name, string source, params string[] references)
    {
        // As MSBuild gives them: the sources relative to the project, and the assembly in obj/ and bin/, which nothing was built into.
        var projectDirectory = directory.Create(name);
        File.WriteAllText(Path.Combine(projectDirectory, "Code.cs"), source);
        var targetPath = Path.Combine(projectDirectory, "bin", $"{name}.dll");
        var targetRefPath = Path.Combine(projectDirectory, "obj", "ref", $"{name}.dll");
        string[] arguments = ["/noconfig", "/nostdlib+", "/target:library", "/nullable:enable", $"/out:{Path.Combine(projectDirectory, "obj", $"{name}.dll")}", $"/refout:{targetRefPath}", $"/reference:{RuntimeReference}", .. references.Select(x => $"/reference:{x}"), "Code.cs"];
        return new DesignTimeUnit(Path.Combine(projectDirectory, $"{name}.csproj"), projectDirectory, "net10.0", name, targetPath, targetRefPath, arguments.ToValueArray());
    }

    private static DesignTimeUnit WithFile(DesignTimeUnit unit, string fileName, string source)
    {
        File.WriteAllText(Path.Combine(unit.ProjectDirectory, fileName), source);
        return unit with { CommandLineArguments = unit.CommandLineArguments.Concat([fileName]).ToValueArray() };
    }

    private static byte[] CompileLibrary(string assemblyName, string source, params string[] references)
    {
        // Against the assemblies of the runtime of the tests, which the generators are loaded into as well.
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(x => !Path.GetFileName(x).StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            assemblyName,
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source)],
            platform.Concat(references).Select(x => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(x)),
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        result.Success.Should().BeTrue(string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static IReadOnlyList<string> GetPublicTypes(ImmutableArray<byte> image)
    {
        using var reader = new PEReader(image);
        var metadata = reader.GetMetadataReader();
        return metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
            .Where(x => (x.Attributes & System.Reflection.TypeAttributes.VisibilityMask) == System.Reflection.TypeAttributes.Public)
            .Select(x => $"{metadata.GetString(x.Namespace)}.{metadata.GetString(x.Name)}")
            .ToList();
    }

    private static Package CreateProjectPackage(params string[] frameworks)
    {
        return new Package("Shop", NuGetVersion.Parse("1.0.1"), null, frameworks.Select(x => new PackageFramework(NuGetFramework.Parse(x), ValueArray<PackageAssembly>.Empty)).ToValueArray(), [], [], [], OtherContracts.None, ProjectPath)
        {
            IsFromProject = true,
            Api = new PackageApi.NotCompiled(),
        };
    }

    private static DesignTimeUnit Unit(string framework)
    {
        return new DesignTimeUnit(ProjectPath, Path.GetDirectoryName(ProjectPath)!, framework, "Shop", "Shop.dll", null, []);
    }

    private static UnitApi Predicted(string framework, ImmutableArray<byte> image)
    {
        return new UnitApi.Predicted(Unit(framework), image, []);
    }

    private static DesignTimeProject WriteAssets(TemporaryDirectory directory, string dependencies, string version)
    {
        var assetsPath = Path.Combine(directory.Path, "project.assets.json");
        File.WriteAllText(assetsPath, $$"""{ "version": 3, "project": { "frameworks": { "net10.0": { "targetAlias": "net10.0", "dependencies": { {{dependencies}} } } } } }""");
        var unit = Unit("net10.0") with { PackageReferences = ImmutableDictionary.CreateRange(StringComparer.OrdinalIgnoreCase, [KeyValuePair.Create("Newtonsoft.Json", version)]) };

        // A collection expression makes an empty ValueArray with the version of Sundew.Base that the library uses.
        return new DesignTimeProject(ProjectPath, assetsPath, new[] { unit }.ToValueArray());
    }
}
