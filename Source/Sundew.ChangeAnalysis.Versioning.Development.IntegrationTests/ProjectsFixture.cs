// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectsFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Tests how the projects of a repository are found, evaluated and turned into the packages that they would be packed into.
/// </summary>
public class ProjectsFixture
{
    private static readonly NuGetVersion Version = new(1, 2, 0);

    [Test]
    public void Find_When_PathIsAnXmlSolution_Then_ItsProjectsInFoldersShouldBeFoundAndAMissingOneNoted()
    {
        using var directory = new TemporaryDirectory();
        var shop = Write(directory, "src/Shop/Shop.csproj", "<Project />");
        var tests = Write(directory, "tests/Shop.Tests/Shop.Tests.fsproj", "<Project />");
        var solution = Write(
            directory,
            "Shop.slnx",
            """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/Shop/Shop.csproj" />
                <Project Path="src/Gone/Gone.csproj" />
              </Folder>
              <Project Path="tests\Shop.Tests\Shop.Tests.fsproj" />
              <Project Path="build/Build.proj" />
            </Solution>
            """);

        var result = ProjectFiles.Find(solution);

        result.IsSuccess.Should().BeTrue();
        result.Value.ProjectFilePaths.Should().Equal(shop, tests);
        result.Value.Notes.Should().ContainSingle().Which.Should().Contain("src/Gone/Gone.csproj");
    }

    [Test]
    public void Find_When_PathIsASolution_Then_ItsProjectsShouldBeFoundWithoutItsSolutionFolders()
    {
        using var directory = new TemporaryDirectory();
        var shop = Write(directory, "src/Shop/Shop.csproj", "<Project />");
        var solution = Write(
            directory,
            "Shop.sln",
            """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "src", "src", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "Shop", "src\Shop\Shop.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            """);

        var result = ProjectFiles.Find(solution);

        result.IsSuccess.Should().BeTrue();
        result.Value.ProjectFilePaths.Should().Equal(shop);
        result.Value.Notes.Should().BeEmpty();
    }

    [Test]
    public void Find_When_PathIsAFolder_Then_ProjectsOutsideOfOutputAndHiddenFoldersShouldBeFound()
    {
        using var directory = new TemporaryDirectory();
        var shop = Write(directory, "src/Shop/Shop.csproj", "<Project />");
        var basic = Write(directory, "src/Legacy/Legacy.vbproj", "<Project />");
        Write(directory, "src/Shop/obj/Shop.csproj", "<Project />");
        Write(directory, "src/Shop/bin/Debug/Shop.csproj", "<Project />");
        Write(directory, ".git/Shop.csproj", "<Project />");
        Write(directory, "src/Shop/Shop.props", "<Project />");

        var result = ProjectFiles.Find(directory.Path);

        result.IsSuccess.Should().BeTrue();
        result.Value.ProjectFilePaths.Should().BeEquivalentTo([shop, basic]);
    }

    [Test]
    public void Find_When_PathDoesNotExist_Then_ResultShouldBeNotFound()
    {
        using var directory = new TemporaryDirectory();

        var result = ProjectFiles.Find(Path.Combine(directory.Path, "Shop.slnx"));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<ProjectError.NotFound>();
    }

    [Test]
    [Arguments("net10.0", new[] { "NET", "NET10_0", "NET10_0_OR_GREATER", "NET5_0_OR_GREATER", "NETCOREAPP", "NETCOREAPP3_1_OR_GREATER" }, new[] { "NET11_0_OR_GREATER", "NETSTANDARD", "NETFRAMEWORK" })]
    [Arguments("netstandard2.0", new[] { "NETSTANDARD", "NETSTANDARD2_0", "NETSTANDARD2_0_OR_GREATER", "NETSTANDARD1_6_OR_GREATER" }, new[] { "NETSTANDARD2_1_OR_GREATER", "NET", "NETCOREAPP" })]
    [Arguments("net472", new[] { "NETFRAMEWORK", "NET472", "NET472_OR_GREATER", "NET461_OR_GREATER" }, new[] { "NET48_OR_GREATER", "NETCOREAPP" })]
    [Arguments("net10.0-windows", new[] { "NET", "NET10_0", "WINDOWS" }, new[] { "NETSTANDARD", "NETFRAMEWORK" })]
    public void Get_Then_TheSymbolsThatTheSdkDefinesForTheFrameworkShouldBeThere(string targetFramework, string[] expectedSymbols, string[] unexpectedSymbols)
    {
        var symbols = FrameworkSymbols.Get(NuGetFramework.Parse(targetFramework));

        symbols.Should().Contain(expectedSymbols).And.NotContain(unexpectedSymbols);
    }

    [Test]
    public void Get_When_TheFrameworkHasAPlatform_Then_ItsVersionAndThoseThatTheSdkSupportsUpToItShouldBeDefined()
    {
        string[] supported = ["10.0.22000.0", "10.0.19041.0", "10.0.18362.0", "10.0.17763.0", "8.0", "7.0"];

        var defaultVersionSymbols = FrameworkSymbols.Get(NuGetFramework.Parse("net8.0-windows"), "7.0", supported);
        var versionSymbols = FrameworkSymbols.Get(NuGetFramework.Parse("net8.0-windows10.0.19041.0"), "10.0.19041.0", supported);
        var unevaluatedSymbols = FrameworkSymbols.Get(NuGetFramework.Parse("net8.0-windows10.0.19041.0"));

        // As the SDK defines them for net8.0-windows, whose default version is 7.0, and for net8.0-windows10.0.19041.0.
        defaultVersionSymbols.Should().Contain(["WINDOWS", "WINDOWS7_0", "WINDOWS7_0_OR_GREATER"]).And.NotContain(["WINDOWS8_0_OR_GREATER", "WINDOWS10_0_17763_0_OR_GREATER"]);
        versionSymbols.Should().Contain(["WINDOWS", "WINDOWS10_0_19041_0", "WINDOWS10_0_19041_0_OR_GREATER", "WINDOWS10_0_17763_0_OR_GREATER", "WINDOWS8_0_OR_GREATER", "WINDOWS7_0_OR_GREATER"])
            .And.NotContain(["WINDOWS10_0_22000_0_OR_GREATER", "WINDOWS10_0_19041"]);
        unevaluatedSymbols.Should().Contain(["WINDOWS", "WINDOWS10_0_19041_0", "WINDOWS10_0_19041_0_OR_GREATER"]);
    }

    [Test]
    public void GetPreprocessorSymbols_When_TheFrameworkHasAPlatform_Then_TheEvaluatedVersionAndTheNormalizedSupportedVersionsShouldBeUsed()
    {
        var framework = Framework(
            "net8.0-windows",
            Properties(("TargetPlatformVersion", "7.0"), ("EffectiveTargetPlatformVersion", "7.0")),
            ("SdkSupportedTargetPlatformVersion", Item("10.0.19041.1", ("NormalizedSupportedTargetPlatformVersion", "10.0.19041.0"))),
            ("SdkSupportedTargetPlatformVersion", Item("8.0")),
            ("SdkSupportedTargetPlatformVersion", Item("7.0")));
        var disabled = framework with { Properties = framework.Properties.SetItem("DisableImplicitFrameworkDefines", "true") };

        var symbols = ProjectPackages.GetPreprocessorSymbols(framework);
        var disabledSymbols = ProjectPackages.GetPreprocessorSymbols(disabled);

        symbols.Should().Contain(["NET8_0", "WINDOWS", "WINDOWS7_0", "WINDOWS7_0_OR_GREATER"]).And.NotContain(["WINDOWS8_0_OR_GREATER", "WINDOWS10_0_19041_1_OR_GREATER"]);
        disabledSymbols.Should().NotContain(["NET8_0", "WINDOWS"]).And.Contain("RELEASE");
    }

    [Test]
    public void GetPreprocessorSymbols_Then_TheDefinedOnesShouldComeWithThoseOfTheFrameworkAndOfARelease()
    {
        var framework = Framework("net10.0", Properties(("DefineConstants", "TRACE;SHOP; RELEASE")));

        var symbols = ProjectPackages.GetPreprocessorSymbols(framework);

        symbols.Should().Contain(["SHOP", "TRACE", "RELEASE", "NET10_0"]).And.OnlyHaveUniqueItems();
    }

    [Test]
    public void Create_When_ReferencesUseCentralPackageManagement_Then_DependenciesShouldBeThoseThatNuGetPacks()
    {
        using var directory = new TemporaryDirectory();
        var projectFilePath = Write(directory, "Shop/Shop.csproj", "<Project />");
        var framework = Framework(
            "net10.0",
            Properties(),
            ("PackageVersion", Item("Newtonsoft.Json", ("Version", "13.0.3"))),
            ("PackageVersion", Item("Polly", ("Version", "8.0.0"))),
            ("PackageVersion", Item("StyleCop.Analyzers", ("Version", "1.3.180"))),
            ("PackageVersion", Item("Microsoft.Build.Utilities.Core", ("Version", "17.0.0"))),
            ("PackageReference", Item("Newtonsoft.Json")),
            ("PackageReference", Item("Polly", ("VersionOverride", "[8.1.0, 9.0.0)"))),
            ("PackageReference", Item("StyleCop.Analyzers", ("PrivateAssets", "all"))),
            ("PackageReference", Item("Microsoft.Build.Utilities.Core", ("ExcludeAssets", "compile"))),
            ("FrameworkReference", Item("Microsoft.NETCore.App", ("IsImplicitlyDefined", "true"))),
            ("FrameworkReference", Item("Microsoft.AspNetCore.App")));
        var project = Project(projectFilePath, Properties(("IsPackable", "true"), ("TargetFramework", "net10.0")), framework);

        var package = ProjectPackages.Create([project], _ => Version).Single();

        package.IsFromProject.Should().BeTrue();
        package.Id.Should().Be("Shop");
        package.Frameworks.Select(x => x.Name).Should().Equal("net10.0");
        package.DependencyGroups.Single().Dependencies.Should().Equal(
            new PackageDependency("Microsoft.AspNetCore.App", null, PackageDependencyKind.FrameworkReference),
            new PackageDependency("Microsoft.Build.Utilities.Core", VersionRange.Parse("17.0.0"), PackageDependencyKind.BuildOnly),
            new PackageDependency("Newtonsoft.Json", VersionRange.Parse("13.0.3"), PackageDependencyKind.Package),
            new PackageDependency("Polly", VersionRange.Parse("[8.1.0, 9.0.0)"), PackageDependencyKind.Package));
    }

    [Test]
    public void Create_When_AFrameworkPrunesPackages_Then_ThoseUpToThePrunedVersionShouldNotBeDependencies()
    {
        using var directory = new TemporaryDirectory();
        var projectFilePath = Write(directory, "Shop/Shop.csproj", "<Project />");
        (string Type, EvaluatedItem Item)[] items =
        [
            ("PackageReference", Item("System.Text.Json", ("Version", "9.0.0"))),
            ("PackageReference", Item("System.Collections.Immutable", ("Version", "11.0.0"))),
            ("PrunePackageReference", Item("System.Text.Json", ("Version", "10.0.32767"))),
            ("PrunePackageReference", Item("System.Collections.Immutable", ("Version", "10.0.32767"))),
        ];

        // A project that targets .NET 10 prunes the packages of all of its frameworks by default, and one that turns it off prunes none.
        var net10 = Framework("net10.0", Properties(("RestorePackagePruningDefault", "true")), items);
        var net8 = Framework("net8.0", Properties(("RestorePackagePruningDefault", "false")), items);
        var unpruned = Framework("net10.0", Properties(("RestorePackagePruningDefault", "true"), ("RestoreEnablePackagePruning", "false")), items);
        var project = Project(projectFilePath, Properties(("IsPackable", "true"), ("TargetFrameworks", "net8.0;net10.0")), net8, net10);
        var unprunedProject = Project(projectFilePath, Properties(("IsPackable", "true"), ("TargetFramework", "net10.0")), unpruned);

        var package = ProjectPackages.Create([project], _ => Version).Single();
        var unprunedPackage = ProjectPackages.Create([unprunedProject], _ => Version).Single();

        package.DependencyGroups.Select(x => x.Dependencies.Select(dependency => dependency.Id).ToList()).Should().AllSatisfy(x => x.Should().Equal("System.Collections.Immutable"));
        unprunedPackage.DependencyGroups.Single().Dependencies.Select(x => x.Id).Should().Equal("System.Collections.Immutable", "System.Text.Json");
    }

    [Test]
    public void Create_When_AProjectReferencesAPackableProject_Then_ItShouldDependOnItsPackageAtTheSharedVersion()
    {
        using var directory = new TemporaryDirectory();
        var shopPath = Write(directory, "Shop/Shop.csproj", "<Project />");
        var moneyPath = Write(directory, "Money/Money.csproj", "<Project />");
        var analyzersPath = Write(directory, "Analyzers/Analyzers.csproj", "<Project />");
        var internalsPath = Write(directory, "Internals/Internals.csproj", "<Project />");
        var shop = Project(
            shopPath,
            Properties(("IsPackable", "true"), ("TargetFramework", "net10.0")),
            Framework(
                "net10.0",
                Properties(),
                ("ProjectReference", Item(moneyPath)),
                ("ProjectReference", Item(analyzersPath, ("ReferenceOutputAssembly", "false"))),
                ("ProjectReference", Item(internalsPath))));
        var money = Project(moneyPath, Properties(("IsPackable", "true"), ("PackageId", "Shop.Money"), ("TargetFramework", "net10.0")), Framework("net10.0", Properties())) with { IsGiven = false };
        var analyzers = Project(analyzersPath, Properties(("IsPackable", "true"), ("TargetFramework", "netstandard2.0")), Framework("netstandard2.0", Properties())) with { IsGiven = false };
        var internals = Project(internalsPath, Properties(("IsPackable", "false"), ("TargetFramework", "net10.0")), Framework("net10.0", Properties())) with { IsGiven = false };

        var packages = ProjectPackages.Create([shop, money, analyzers, internals], _ => Version);

        packages.Select(x => x.Id).Should().Equal("Shop");
        packages[0].DependencyGroups.Single().Dependencies.Should().Equal(new PackageDependency("Shop.Money", VersionRange.Parse("1.2.0"), PackageDependencyKind.Package));
    }

    [Test]
    public void Create_When_FilesArePacked_Then_TheyShouldBeHashedByTheirPathsInThePackage()
    {
        using var directory = new TemporaryDirectory();
        var projectFilePath = Write(directory, "Shop/Shop.csproj", "<Project />");
        var readme = Write(directory, "README.md", "# Shop\n");
        var targets = Write(directory, "Shop/build/Shop.targets", "<Project />");
        var framework = Framework(
            "net10.0",
            Properties(),
            ("None", Item(readme, ("Pack", "true"), ("PackagePath", "\\docs"))),
            ("None", Item("build/Shop.targets", ("FullPath", targets), ("Pack", "true"), ("PackagePath", "build/"))),
            ("None", Item("notes.txt", ("FullPath", Path.Combine(directory.Path, "Shop", "notes.txt")))),
            ("Content", Item("data/prices.json", ("FullPath", Path.Combine(directory.Path, "Shop", "data", "prices.json")))));
        var project = Project(projectFilePath, Properties(("IsPackable", "true"), ("TargetFramework", "net10.0"), ("GenerateDocumentationFile", "true")), framework);

        var package = ProjectPackages.Create([project], _ => Version).Single();

        package.Files.Select(x => x.Path).Should().Equal("build/Shop.targets", "content/data/prices.json", "contentFiles/any/net10.0/data/prices.json", "docs/README.md", "lib/net10.0/Shop.xml");
        package.Files.Single(x => x.Path == "docs/README.md").Hash.Should().NotBeEmpty();
        package.Files.Single(x => x.Path == "content/data/prices.json").Hash.Should().BeEmpty("the file is not there before the build");
        package.OtherContracts.Should().Be(OtherContracts.MSBuild);
        package.DebugInformation.Single().HasDocumentationFile.Should().BeTrue();
    }

    [Test]
    public void Create_When_TheProjectIsATool_Then_ItsPackageShouldHaveTheCommandLineAndNoFrameworksOrDependencies()
    {
        using var directory = new TemporaryDirectory();
        var projectFilePath = Write(directory, "Shop.Tool/Shop.Tool.csproj", "<Project />");
        var source = Write(directory, "Shop.Tool/Program.cs", "internal static class Program { }");
        var framework = Framework("net10.0", Properties(), ("Compile", Item("Program.cs", ("FullPath", source))), ("PackageReference", Item("Newtonsoft.Json", ("Version", "13.0.3"))));
        var project = Project(projectFilePath, Properties(("IsPackable", "true"), ("PackAsTool", "true"), ("TargetFramework", "net10.0"), ("LangVersion", "preview")), framework);

        var package = ProjectPackages.Create([project], _ => Version).Single();

        package.OtherContracts.Should().Be(OtherContracts.CommandLine);
        package.Frameworks.Should().BeEmpty();
        package.DependencyGroups.Should().BeEmpty();
        package.Metadata.Should().Contain(new PackageMetadataValue("packageTypes", "<packageType name=\"DotnetTool\">"));
        var debugInformation = package.DebugInformation.Single();
        debugInformation.AssemblyPath.Should().Be("tools/net10.0/any/Shop.Tool.dll");
        debugInformation.IsTool.Should().BeTrue();
        debugInformation.IsToolEntryPoint.Should().BeTrue();
        debugInformation.ProjectFilePath.Should().Be(projectFilePath);
        debugInformation.DebugInformation.Documents.Should().Equal(source);
        debugInformation.CompilationInputs.CanCompile.Should().BeFalse();
    }

    [Test]
    public void Create_When_ProjectIsATestProjectOrNotGiven_Then_ItShouldHaveNoPackage()
    {
        using var directory = new TemporaryDirectory();
        var tests = Project(Write(directory, "Shop.Tests/Shop.Tests.csproj", "<Project />"), Properties(("IsPackable", "true"), ("IsTestProject", "true"), ("TargetFramework", "net10.0")), Framework("net10.0", Properties()));
        var referenced = Project(Write(directory, "Shop/Shop.csproj", "<Project />"), Properties(("IsPackable", "true"), ("TargetFramework", "net10.0")), Framework("net10.0", Properties())) with { IsGiven = false };

        var packages = ProjectPackages.Create([tests, referenced], _ => Version);

        packages.Should().BeEmpty();
    }

    [Test]
    public async Task EvaluateAsync_When_AProjectTargetsFrameworksAndReferencesAProject_Then_EachFrameworkAndTheReferenceShouldBeEvaluated()
    {
        using var directory = new TemporaryDirectory();
        var shopPath = Write(directory, "Shop/Shop.csproj", "<Project />");
        var moneyPath = Write(directory, "Money/Money.csproj", "<Project />");
        var runner = new CannedRunner();
        runner.Add(shopPath, null, Json([("IsPackable", "true"), ("TargetFrameworks", "net8.0;net10.0")]));
        runner.Add(shopPath, "net8.0", Json([("IsPackable", "true"), ("TargetFramework", "net8.0")]));
        runner.Add(shopPath, "net10.0", Json([("IsPackable", "true"), ("TargetFramework", "net10.0")], ("ProjectReference", "..\\Money\\Money.csproj", moneyPath)));
        runner.Add(moneyPath, null, Json([("IsPackable", "true"), ("TargetFramework", "net10.0")]));

        var result = await new ProjectEvaluator(runner, 2).EvaluateAsync([shopPath]);

        result.IsSuccess.Should().BeTrue(result.IsSuccess ? string.Empty : result.Error.Message);
        result.Value.Select(x => (x.ProjectFilePath, x.IsGiven)).Should().Equal((shopPath, true), (moneyPath, false));
        result.Value[0].Frameworks.Select(x => x.TargetFramework).Should().Equal("net8.0", "net10.0");
        result.Value[1].Frameworks.Select(x => x.TargetFramework).Should().Equal("net10.0");
        runner.Requests.Should().AllSatisfy(x => x.GlobalProperties.Should().Contain("Configuration", "Release"));
        runner.Requests.Should().HaveCount(4);
    }

    [Test]
    public async Task EvaluateAsync_When_MSBuildFails_Then_TheErrorShouldTellTheProjectAndTheOutput()
    {
        using var directory = new TemporaryDirectory();
        var shopPath = Write(directory, "Shop/Shop.csproj", "<Project />");
        var runner = new CannedRunner();
        runner.Add(shopPath, null, new ProjectEvaluationOutput(1, "Shop.csproj(3,1): error MSB4025: The project file could not be loaded.", string.Empty));

        var result = await new ProjectEvaluator(runner).EvaluateAsync([shopPath]);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<ProjectError.EvaluationFailed>();
        result.Error.Message.Should().Contain(shopPath).And.Contain("MSB4025");
    }

    [Test]
    public async Task EvaluateAsync_When_AProjectReferencesATestPlatform_Then_ItShouldBeATestProjectThatIsNotPacked()
    {
        using var directory = new TemporaryDirectory();
        var testsPath = Write(directory, "Shop.Tests/Shop.Tests.csproj", "<Project />");
        var analyzersPath = Write(directory, "Shop.Analyzers/Shop.Analyzers.csproj", "<Project />");
        var runner = new CannedRunner();

        // Without the props that a restore imports, the SDK leaves a test project packable, as it evaluates IsTestProject as empty.
        runner.Add(testsPath, null, Json([("IsPackable", "true"), ("IsTestProject", string.Empty), ("TargetFrameworks", "net8.0;net10.0")], ("PackageReference", "Microsoft.NET.Test.Sdk", testsPath)));
        runner.Add(analyzersPath, null, Json([("IsPackable", "true"), ("TargetFramework", "net10.0")], ("PackageReference", "TUnit.Core", analyzersPath)));
        runner.Add(analyzersPath, "net10.0", Json([("IsPackable", "true"), ("TargetFramework", "net10.0")], ("PackageReference", "TUnit.Core", analyzersPath)));

        var result = await new ProjectEvaluator(runner).EvaluateAsync([testsPath, analyzersPath]);

        result.IsSuccess.Should().BeTrue(result.IsSuccess ? string.Empty : result.Error.Message);
        result.Value.Select(x => (Path.GetFileName(x.ProjectFilePath), x.IsTestProject, x.IsPackable)).Should().BeEquivalentTo([("Shop.Analyzers.csproj", false, true), ("Shop.Tests.csproj", true, false)]);
        runner.Requests.Where(x => x.ProjectFilePath == testsPath).Should().ContainSingle("a project that is not packed is not evaluated for its frameworks");
        runner.Requests.Where(x => x.ProjectFilePath == analyzersPath && x.GlobalProperties.ContainsKey("TargetFramework")).Should().ContainSingle()
            .Which.Targets.Should().Equal(ProjectEvaluator.PruningTarget);
    }

    private static string Write(TemporaryDirectory directory, string relativePath, string text)
    {
        var path = Path.GetFullPath(Path.Combine(directory.Path, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static ImmutableDictionary<string, string> Properties(params (string Name, string Value)[] properties)
    {
        return properties.ToImmutableDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static EvaluatedItem Item(string identity, params (string Name, string Value)[] metadata)
    {
        return new EvaluatedItem(identity, metadata.Append(("Identity", identity)).ToImmutableDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase));
    }

    private static EvaluatedFramework Framework(string targetFramework, ImmutableDictionary<string, string> properties, params (string Type, EvaluatedItem Item)[] items)
    {
        return new EvaluatedFramework(
            targetFramework,
            properties.SetItem("TargetFramework", targetFramework),
            items.GroupBy(x => x.Type).ToImmutableDictionary(x => x.Key, x => x.Select(item => item.Item).ToValueArray(), StringComparer.OrdinalIgnoreCase));
    }

    private static EvaluatedProject Project(string projectFilePath, ImmutableDictionary<string, string> properties, params EvaluatedFramework[] frameworks)
    {
        return new EvaluatedProject(projectFilePath, properties, frameworks.ToValueArray());
    }

    private static ProjectEvaluationOutput Json((string Name, string Value)[] properties, params (string Type, string Identity, string FullPath)[] items)
    {
        var json = JsonSerializer.Serialize(new
        {
            Properties = properties.ToDictionary(x => x.Name, x => x.Value),
            Items = items.GroupBy(x => x.Type).ToDictionary(x => x.Key, x => x.Select(item => new Dictionary<string, string> { ["Identity"] = item.Identity, ["FullPath"] = item.FullPath }).ToArray()),
        });
        return new ProjectEvaluationOutput(0, json, string.Empty);
    }

    /// <summary>
    /// Gives the output that MSBuild would give for a project and a target framework.
    /// </summary>
    private sealed class CannedRunner : IProjectEvaluationRunner
    {
        private readonly Dictionary<(string ProjectFilePath, string? TargetFramework), ProjectEvaluationOutput> outputs = [];

        public ConcurrentQueue<ProjectEvaluationRequest> Requests { get; } = new();

        public void Add(string projectFilePath, string? targetFramework, ProjectEvaluationOutput output)
        {
            this.outputs[(projectFilePath, targetFramework)] = output;
        }

        public Task<R<ProjectEvaluationOutput, ProjectError>> RunAsync(ProjectEvaluationRequest request, CancellationToken cancellationToken)
        {
            this.Requests.Enqueue(request);
            var output = this.outputs[(request.ProjectFilePath, request.GlobalProperties.GetValueOrDefault("TargetFramework"))];
            return Task.FromResult<R<ProjectEvaluationOutput, ProjectError>>(R.Success(output));
        }
    }
}
