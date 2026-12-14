// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageReaderFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Tests reading packages from .nupkg files, from folders of them and from the folders of extracted packages.
/// </summary>
public class PackageReaderFixture
{
    private const string Order = "namespace Shop; public class Order { }";

    [Test]
    public void ReadPackage_When_PackageHasAssembliesAndFiles_Then_PackageShouldHaveThem()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.2.3").WithAssembly(["net10.0", "netstandard2.0"], Order)
            .WithFile("lib/net10.0/Shop.xml", "<doc />").WithFile("lib/net10.0/Shop.pdb", "symbols").WithFile("README.md", "Shop")
            .WithMetadata("<description>A shop.</description>");

        var result = TestPackages.Read(sample, directory, "abc123");

        result.Id.Should().Be("Shop");
        result.Version.ToNormalizedString().Should().Be("1.2.3");
        result.RepositoryCommit.Should().Be("abc123");
        result.Frameworks.Select(x => x.Name).Should().Equal("net10.0", "netstandard2.0");
        result.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Path).Should().Equal("lib/net10.0/Shop.dll", "lib/netstandard2.0/Shop.dll");
        result.Frameworks[0].Assemblies[0].FileName.Should().Be("Shop.dll");

        // The manifest, the files of the packaging and the assemblies with their symbols are not other files.
        result.Files.Select(x => x.Path).Should().Equal("README.md", "lib/net10.0/Shop.xml");
        result.Metadata.Select(x => $"{x.Name}: {x.Value}").Should().Equal("authors: Sundews", "description: A shop.", "repository: type=\"git\" url=\"https://example.com/sample.git\"");
        result.OtherContracts.Should().Be(OtherContracts.None);
        result.ToString().Should().Be("Shop 1.2.3");
    }

    [Test]
    public void ReadPackage_When_PackageHasReferenceAssemblies_Then_CodeShouldCompileAgainstThem()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order, folder: "ref").WithAssembly("net10.0", Order);

        var result = TestPackages.Read(sample, directory);

        result.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Path).Should().Equal("ref/net10.0/Shop.dll");
        result.Files.Should().BeEmpty();
    }

    [Test]
    public void ReadPackage_When_FrameworkHasNoAssemblies_Then_FrameworkShouldBeThereWithoutAssemblies()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0").WithAssembly("netstandard2.0", Order).WithEmptyFramework("net472").WithFile("lib/net10.0/de/Shop.resources.dll", "resources");

        var result = TestPackages.Read(sample, directory);

        result.Frameworks.Select(x => $"{x.Name} {x.Assemblies.Count}").Should().Equal("net472 0", "netstandard2.0 1");
    }

    [Test]
    public void ReadPackage_When_PackageHasDependencies_Then_TheyShouldBeGroupedByFramework()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order)
            .WithDependency("net10.0", "Money", "1.0.0", "Build,Analyzers")
            .WithDependency("net10.0", "Analyzer", "[2.0.0, 3.0.0)", "Build,Analyzers,Compile")
            .WithDependency(".NETStandard2.0", "Money", "1.0.0")
            .WithFrameworkReference("net10.0", "Microsoft.AspNetCore.App");

        var result = TestPackages.Read(sample, directory);

        result.DependencyGroups.Select(x => $"{x.Framework.GetShortFolderName()}: {string.Join(", ", x.Dependencies.Select(dependency => $"{dependency.Id} {dependency.Versions} {dependency.Kind}"))}").Should().Equal(
            "net10.0: Analyzer [2.0.0, 3.0.0) BuildOnly, Microsoft.AspNetCore.App  FrameworkReference, Money 1.0.0 Package",
            "netstandard2.0: Money 1.0.0 Package");
    }

    [Test]
    public void ReadPackage_When_DependenciesHaveNoGroup_Then_TheyShouldBeForAnyFramework()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithDependency(null, "Money", "1.0.0");

        var result = TestPackages.Read(sample, directory);

        result.DependencyGroups.Select(x => $"{x.Framework.GetShortFolderName()}: {string.Join(", ", x.Dependencies.Select(dependency => dependency.Id))}").Should().Equal("any: Money");
    }

    [Test]
    public void ReadPackage_When_PackageIsAToolWithBuildFilesAndAnalyzers_Then_OtherContractsShouldSaySo()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0")
            .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>")
            .WithFile("tools/net10.0/any/Shop.dll", "tool")
            .WithFile("buildTransitive/Shop.props", "<Project />")
            .WithFile("analyzers/dotnet/cs/Shop.Generator.dll", "generator");

        var result = TestPackages.Read(sample, directory);

        result.OtherContracts.Should().Be(OtherContracts.CommandLine | OtherContracts.MSBuild | OtherContracts.Analyzers);
        result.Frameworks.Should().BeEmpty();
    }

    [Test]
    public void ReadPackage_When_PackageIsAToolWithDebugInformation_Then_ItsSourcesAndTheAssemblyOfItsCommandShouldBeKnown()
    {
        using var directory = new TemporaryDirectory();
        var sourcePath = Path.Combine(directory.Path, "Program.cs");
        File.WriteAllText(sourcePath, "namespace Shop.Tool; internal static class Program { public static void Main() { } }");
        var sample = new SamplePackage("Shop.Tool", "1.0.0")
            .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>")
            .WithSources("net10.0", [sourcePath], SampleSymbols.Packed, isTool: true)
            .WithSources("net10.0", [sourcePath], SampleSymbols.Packed, assemblyName: "Shop.Library", isTool: true)
            .WithFile("tools/net10.0/any/Shop.Tool.xml", "<doc />")
            .WithFile("tools/net10.0/any/DotnetToolSettings.xml", "<DotNetCliTool Version=\"1\"><Commands><Command Name=\"shop\" EntryPoint=\"Shop.Tool.dll\" Runner=\"dotnet\" /></Commands></DotNetCliTool>");

        var result = TestPackages.Read(sample, directory);

        // The assemblies of a tool are no API, so their sources tell what changed, and the settings of the tool tell the one that its command runs from one that it brings along.
        result.DebugInformation.Select(x => $"{x.AssemblyPath} {x.IsTool} {x.IsToolEntryPoint}").Should().Equal("tools/net10.0/any/Shop.Library.dll True False", "tools/net10.0/any/Shop.Tool.dll True True");
        result.DebugInformation[1].DebugInformation.Documents.Should().Contain(x => x.EndsWith("Program.cs", StringComparison.Ordinal));
        result.Files.Select(x => x.Path).Should().Contain(["tools/net10.0/any/DotnetToolSettings.xml", "tools/net10.0/any/Shop.Tool.dll", "tools/net10.0/any/Shop.Tool.pdb", "tools/net10.0/any/Shop.Tool.xml"]);
    }

    [Test]
    [Arguments("Shop.Tool.dll", SampleSymbols.None, "tools/net10.0/any/Shop.Library.dll False")]
    [Arguments("shop.exe", SampleSymbols.Packed, "tools/net10.0/any/Shop.Library.dll True", "tools/net10.0/any/Shop.Tool.dll True")]
    public void ReadPackage_When_TheCommandOfAToolRunsAnAssemblyWithoutDebugInformationOrOneThatIsNotThere_Then_OnlyAMissingOneShouldMakeEveryAssemblyOne(string entryPoint, SampleSymbols toolSymbols, params string[] expected)
    {
        // An assembly without debug information is still the one that the command runs, while an executable that is not in the package may be one of any of them.
        using var directory = new TemporaryDirectory();
        var sourcePath = Path.Combine(directory.Path, "Program.cs");
        File.WriteAllText(sourcePath, "namespace Shop.Tool; internal static class Program { public static void Main() { } }");
        var sample = new SamplePackage("Shop.Tool", "1.0.0")
            .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>")
            .WithSources("net10.0", [sourcePath], toolSymbols, isTool: true)
            .WithSources("net10.0", [sourcePath], SampleSymbols.Packed, assemblyName: "Shop.Library", isTool: true)
            .WithFile("tools/net10.0/any/DotnetToolSettings.xml", $"<DotNetCliTool Version=\"1\"><Commands><Command Name=\"shop\" EntryPoint=\"{entryPoint}\" Runner=\"dotnet\" /></Commands></DotNetCliTool>");

        var result = TestPackages.Read(sample, directory);

        result.DebugInformation.Select(x => $"{x.AssemblyPath} {x.IsToolEntryPoint}").Should().Equal(expected);
    }

    [Test]
    public void Read_When_FolderHasPackages_Then_EachPackageShouldBeReadExceptSymbolPackages()
    {
        using var directory = new TemporaryDirectory();
        var shop = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order);
        var path = TestPackages.WriteAll(directory.Create("packages"), shop, new SamplePackage("Money", "1.0.0").WithAssembly("net10.0", Order, "Money"));
        File.Copy(Path.Combine(path, shop.FileName), Path.Combine(path, "Shop.1.0.0.snupkg"));
        File.Copy(Path.Combine(path, shop.FileName), Path.Combine(path, "Shop.1.0.0.symbols.nupkg"));

        var result = PackageReader.Read(path);

        result.TryGet(out var packages, out _).Should().BeTrue();
        packages!.Select(x => x.ToString()).Should().Equal("Money 1.0.0", "Shop 1.0.0");
    }

    [Test]
    public void Read_When_FolderIsAnExtractedPackage_Then_PackageShouldBeTheSameAsFromItsFile()
    {
        using var directory = new TemporaryDirectory();
        var sample = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithFile("README.md", "Shop").WithDependency("net10.0", "Money", "1.0.0");
        var versionPath = sample.Extract(directory.Create("global"));

        var fromFolder = PackageReader.Read(versionPath);
        var fromFile = PackageReader.ReadPackage(Path.Combine(versionPath, sample.FileName));

        fromFolder.TryGet(out var packages, out _).Should().BeTrue();
        fromFile.TryGet(out var package, out _).Should().BeTrue();
        var folderPackage = packages!.Single();
        folderPackage.Source.Should().Be(versionPath);
        folderPackage.Files.Should().Equal(package!.Files);
        folderPackage.Metadata.Should().Equal(package.Metadata);
        folderPackage.DependencyGroups.Should().Equal(package.DependencyGroups);
        folderPackage.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Path).Should().Equal(package.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Path));
    }

    [Test]
    public void Read_When_PathDoesNotExist_Then_ErrorShouldSaySo()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "missing");

        var result = PackageReader.Read(path);

        result.TryGet(out _, out var error).Should().BeFalse();
        error.Should().Be(PackageError._NotFound(path));
    }

    [Test]
    public void Read_When_FolderHasNoPackage_Then_ErrorShouldSaySo()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "notes.txt"), "Nothing");

        var result = PackageReader.Read(directory.Path);

        result.TryGet(out _, out var error).Should().BeFalse();
        error.Should().Be(PackageError._NoPackages(directory.Path));
    }

    [Test]
    public void Read_When_FolderHasAPackageTwice_Then_ErrorShouldSaySo()
    {
        using var directory = new TemporaryDirectory();
        var path = TestPackages.WriteAll(directory.Path, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "1.1.0").WithAssembly("net10.0", Order));

        var result = PackageReader.Read(path);

        result.TryGet(out _, out var error).Should().BeFalse();
        error.Should().Be(PackageError._DuplicatePackage(path, "Shop"));
    }

    [Test]
    public void ReadPackage_When_FileIsNotAPackage_Then_ErrorShouldSayItIsInvalid()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "Shop.1.0.0.nupkg");
        File.WriteAllText(path, "This is not a zip file.");

        var result = PackageReader.ReadPackage(path);

        result.TryGet(out _, out var error).Should().BeFalse();
        error.Should().BeOfType<PackageError.Invalid>().Which.Path.Should().Be(path);
    }

    [Test]
    public void ReadPackage_When_ManifestHasNoValidVersion_Then_ErrorShouldSayItIsInvalid()
    {
        using var directory = new TemporaryDirectory();
        var path = new SamplePackage("Shop", "not-a-version").Write(directory.Path);

        var result = PackageReader.ReadPackage(path);

        result.TryGet(out _, out var error).Should().BeFalse();
        error.Should().Be(PackageError._Invalid(path, "its .nuspec file has no id or no valid version."));
        error!.Message.Should().StartWith($"'{path}' is not a package that can be read");
    }

    [Test]
    public void Find_When_VersionsAreInTheGlobalPackagesFolder_Then_LowestVersionThatIsAcceptedShouldBeFound()
    {
        using var directory = new TemporaryDirectory();
        var root = directory.Create("global");
        foreach (var version in new[] { "1.0.0", "1.5.0", "2.0.0" })
        {
            new SamplePackage("Money", version).WithAssembly("net10.0", Order, "Money").Extract(root);
        }

        var source = new GlobalPackagesFolder(root);

        source.Find("Money", NuGet.Versioning.VersionRange.Parse("1.1.0"))?.ToString().Should().Be("Money 1.5.0");
        source.Find("MONEY", NuGet.Versioning.VersionRange.Parse("[2.0.0]"))?.ToString().Should().Be("Money 2.0.0");
        source.Find("Money", NuGet.Versioning.VersionRange.Parse("3.0.0")).Should().BeNull();
        source.Find("Other", NuGet.Versioning.VersionRange.All).Should().BeNull();
    }

    [Test]
    public void Find_When_PackagesWereRead_Then_LowestVersionThatIsAcceptedShouldBeFound()
    {
        using var directory = new TemporaryDirectory();
        var packages = new[] { "2.0.0", "1.0.0", "1.5.0" }.Select(x => TestPackages.Read(new SamplePackage("Money", x).WithAssembly("net10.0", Order, "Money"), directory));

        var source = new PackageSet(packages);

        source.Find("money", NuGet.Versioning.VersionRange.Parse("1.1.0"))?.ToString().Should().Be("Money 1.5.0");
        source.Find("Money", NuGet.Versioning.VersionRange.Parse("3.0.0")).Should().BeNull();
    }

    [Test]
    public void GetDefaultPath_When_VariableIsNotSet_Then_PathShouldBeInTheHomeFolder()
    {
        var expected = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } variable
            ? variable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        GlobalPackagesFolder.GetDefaultPath().Should().Be(expected);
    }

    [Test]
    [Arguments(SampleSymbols.SymbolPackage)]
    [Arguments(SampleSymbols.Packed)]
    [Arguments(SampleSymbols.Embedded)]
    [Arguments(SampleSymbols.None)]
    public void ReadPackage_When_AssemblyHasDebugInformation_Then_ItShouldBeReadWhereverTheBuildPutIt(SampleSymbols symbols)
    {
        using var directory = new TemporaryDirectory();
        var sourcePath = Path.Combine(directory.Create("source"), "Order.cs");
        File.WriteAllText(sourcePath, "namespace Shop; public class Order { public void Send() { } }");
        var path = new SamplePackage("Shop", "1.0.0").WithSources("net10.0", [sourcePath], symbols, ["RELEASE"]).Write(directory.Create("packages"));

        var result = PackageReader.ReadPackage(path);

        result.IsSuccess.Should().BeTrue();
        if (symbols == SampleSymbols.None)
        {
            result.Value!.DebugInformation.Should().BeEmpty();
            return;
        }

        var debugInformation = result.Value!.DebugInformation.Should().ContainSingle().Subject;
        debugInformation.AssemblyPath.Should().Be("lib/net10.0/Shop.dll");
        debugInformation.Framework.GetShortFolderName().Should().Be("net10.0");
        debugInformation.DebugInformation.Documents.Should().Equal(sourcePath);
        debugInformation.DebugInformation.GetParseOptions().PreprocessorSymbolNames.Should().Equal("RELEASE");
        result.Value.Files.Should().NotContain(x => x.Path.EndsWith(".pdb", StringComparison.Ordinal));
    }
}