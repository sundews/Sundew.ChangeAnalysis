// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Git.Development.IntegrationTests;
using Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// Tests the prediction of sva from the projects of a git repository, which MSBuild evaluates as they are and as they were at the tag of the release, before anything is built.
/// The projects are restored first, as a pipeline restores them before the prediction, and the packages of the release are packed from the tag into a feed of the repository.
/// </summary>
[ParallelLimiter<DotnetParallelLimit>]
public class ProjectFixture
{
    private const string LibraryProjectPath = Release.LibraryProjectPath;
    private const string OrderPath = Release.OrderPath;
    private const string Order = Release.Order;
    private const string OrderOfDotnet10 = "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n#if NET10_0_OR_GREATER\n\n    public int Ten() => 10;\n#endif\n}\n";

    private static string LibraryOfDotnet8 => Release.Library("<PackageId>Shop</PackageId><AssemblyName>Shop</AssemblyName>", "<Compile Include=\"..\\Shop\\*.cs\" />", "net8.0", "8.6.2");

    [Test]
    public async Task Run_When_OnlyATestProjectChanged_Then_BumpShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Write("tests/Shop.Tests/OrderTests.cs", "namespace Shop.Tests;\n\npublic class OrderTests\n{\n    public void Count() { }\n}\n");

        // The test project is among the projects, and is a test project by its reference to Microsoft.NET.Test.Sdk only, as one made from a template.
        var result = await release.RunAsync(projectsPath: ".");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("Shop against its project at v.1.0.0").And.Contain("and its public API against Shop 1.0.0").And.NotContain("Shop.Tests against").And.NotContain("SVA1003");
    }

    [Test]
    public async Task Run_When_ATestProjectWasDeletedAndAnotherAdded_Then_BumpShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Delete("tests/Shop.Tests/Shop.Tests.csproj");
        release.Repository.Delete("tests/Shop.Tests/OrderTests.cs");
        release.Repository.Write("tests/Shop.IntegrationTests/Shop.IntegrationTests.csproj", Release.TestProject());
        release.Repository.Write("tests/Shop.IntegrationTests/OrderTests.cs", "namespace Shop.IntegrationTests;\n\npublic class OrderTests { }\n");

        var result = await release.RunAsync(projectsPath: ".");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().NotContain("MA51").And.NotContain("MI21");
    }

    [Test]
    public async Task Run_When_ABodyChanged_Then_BumpShouldBePatchWithTheApiCompared()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA01 patch: The method 'Shop.Order.Count' changed, and the public API shows no difference for it. (Shop.dll, net10.0) at src/Shop/Order.cs(5)")
            .And.NotContain("The next version")
            .And.NotContain("The public API was not compared");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("prediction").GetBoolean().Should().BeTrue();
        resultFile.RootElement.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
        resultFile.RootElement.TryGetProperty("nextVersion", out _).Should().BeFalse();
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("base").GetString().Should().Be("project");
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("apiBase").GetString().Should().Be("package");
        package.TryGetProperty("changedDeclarations", out _).Should().BeFalse();
        resultFile.RootElement.GetProperty("sdk").GetProperty("version").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task Run_When_APackableProjectWasAdded_Then_BumpShouldBeMinor()
    {
        using var release = new Release();
        release.Repository.Write("src/Shop.Money/Shop.Money.csproj", Release.Library());
        release.Repository.Write("src/Shop.Money/Amount.cs", "namespace Shop.Money;\n\npublic class Amount { }\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine);
        result.Error.Should().Contain("Shop.Money was not packed at v.1.0.0")
            .And.Contain("  MI21 minor: Shop.Money was added to packages that were released before, which share their version.");
    }

    [Test]
    public async Task Run_When_APackableProjectWasDeleted_Then_BumpShouldBeMajor()
    {
        using var release = new Release(withMoney: true);
        release.Repository.Delete("src/Shop.Money/Shop.Money.csproj");
        release.Repository.Delete("src/Shop.Money/Amount.cs");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("Shop.Money 1.0.0 was packed at v.1.0.0")
            .And.Contain("its project src/Shop.Money/Shop.Money.csproj was deleted")
            .And.Contain("  MA51 major: Shop.Money was removed from the packages that share their version, so its consumers get no new version of it.")
            .And.Contain("and 1 removed package");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var removed = resultFile.RootElement.GetProperty("removedPackages")[0];
        removed.GetProperty("id").GetString().Should().Be("Shop.Money");
        removed.GetProperty("rule").GetString().Should().Be("MA51");
        resultFile.RootElement.TryGetProperty("nextVersion", out _).Should().BeFalse();
    }

    [Test]
    public async Task Run_When_AProjectWasMadeNotPackable_Then_BumpShouldBeMajor()
    {
        using var release = new Release(withMoney: true);
        release.Repository.Write("src/Shop.Money/Shop.Money.csproj", Release.Library("<IsPackable>false</IsPackable>"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("its project src/Shop.Money/Shop.Money.csproj is not packable anymore")
            .And.Contain("  MA51 major: Shop.Money was removed");
    }

    [Test]
    public async Task Run_When_ATargetFrameworkWasRemoved_Then_BumpShouldBeMajor()
    {
        using var release = new Release(targetFrameworks: "net8.0;net10.0");
        release.Repository.Write(LibraryProjectPath, Release.Library(targetFrameworks: "net10.0"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("  MA01 major:").And.Contain("net8.0");
    }

    [Test]
    public async Task Run_When_ADependencyWasRaisedToANewMajorVersionInCentralPackageManagement_Then_BumpShouldBeMinorWithANote()
    {
        using var release = new Release(centralPackages: "<PackageVersion Include=\"Newtonsoft.Json\" Version=\"12.0.3\" />");
        release.Repository.Write("Directory.Packages.props", Release.CentralPackages("<PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine);
        result.Error.Should().Contain("  MI02 minor: The dependency on Newtonsoft.Json was raised from 12.0.3 to 13.0.3, a new major version, and its types are not in the public API. (net10.0)");
    }

    [Test]
    public async Task Run_When_APackedReadmeChanged_Then_BumpShouldBePatch()
    {
        using var release = new Release(packsReadme: true);
        release.Repository.Write("src/Shop/README.md", "# Shop\n\nOrders, and how many there are.\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA07 patch: The file 'README.md' was changed.").And.NotContain("PA11");
    }

    [Test]
    public async Task Run_When_AReferenceToAPackageThatTheFrameworkPrunesWasAdded_Then_ItShouldNotBeADependency()
    {
        using var release = new Release();
        release.Repository.Write(LibraryProjectPath, Release.Library(items: "<PackageReference Include=\"System.Text.Json\" Version=\"9.0.0\" />"));

        // The restore downloads a package that is referenced directly, also one that it leaves out of the dependencies.
        new SamplePackage("System.Text.Json", "9.0.0").WithAssembly("netstandard2.0", "namespace System.Text.Json { public static class JsonSerializer { } }").Write(release.FeedPath);

        var result = await release.RunAsync();

        // NuGet leaves a package that .NET 10 has a newer version of out of the dependencies of the package, so only the project file changed.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("  PA09 patch: The project file changed.").And.NotContain("System.Text.Json").And.NotContain("MI02");
    }

    [Test]
    public async Task Run_When_CodeForAVersionOfThePlatformChanged_Then_BumpShouldBePatch()
    {
        const string order = "namespace Shop;\n\npublic class Order\n{\n    public int Count()\n    {\n#if WINDOWS7_0_OR_GREATER\n        return 1;\n#else\n        return 0;\n#endif\n    }\n}\n";
        using var release = new Release(targetFrameworks: "net10.0-windows", order: order);
        release.Repository.Write(OrderPath, order.Replace("return 1;", "return 2;"));

        var result = await release.RunAsync();

        // The SDK defines WINDOWS7_0_OR_GREATER for net10.0-windows, whose default version is 7.0, so the change is in code that the build compiles.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("PA01 patch: The method 'Shop.Order.Count' changed").And.NotContain("NO01");
    }

    [Test]
    public async Task Run_When_TheDeclaredVersionIsTheNextMajorVersion_Then_BumpShouldBeMajor()
    {
        using var release = new Release();
        release.Repository.Write(LibraryProjectPath, Release.Library(version: "2.0.0"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("Shop declares the version 2.0.0, which is a major bump from 1.0.0, so the bump is at least that.")
            .And.Contain("the version that the projects declare raises the bump to a major bump.");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("declaredLevel").GetString().Should().Be("major");
    }

    [Test]
    public async Task Run_When_SeveralProjectsPackOneIdWithVersionsOfTheirOwnAndNothingChanged_Then_BumpShouldBeNone()
    {
        // Each project has a version of its own, so none may be compared with that of another.
        using var release = new Release(setUp: x => WriteTools(x, ("Tool", 11), ("Tool-net10.0", 10), ("Tool-net8.0", 8)));
        release.Repository.Write("tests/Shop.Tests/OrderTests.cs", "namespace Shop.Tests;\n\npublic class OrderTests\n{\n    public void Count() { }\n}\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("declares the version");
    }

    [Test]
    public async Task Run_When_TheVersionThatProjectsWithOneIdShareIsRaised_Then_EachShouldBeComparedWithItsOwnVersion()
    {
        using var release = new Release(setUp: x => WriteTools(x, ("Tool", 10), ("Tool-net8.0", 8)));
        WriteTools(release.Repository, "7.0", ("Tool", 10), ("Tool-net8.0", 8));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Tool declares the version 10.7.0, which is a minor bump from 10.6.2, so the bump is at least that.")
            .And.Contain("Shop.Tool declares the version 8.7.0, which is a minor bump from 8.6.2, so the bump is at least that.")
            .And.NotContain("major");
    }

    [Test]
    public async Task Run_When_AProjectForANewVersionOfDotnetTakesTheFolderOfThePreviousOne_Then_NeitherShouldDeclareABump()
    {
        using var release = new Release(setUp: x => WriteTools(x, ("Tool", 10), ("Tool-net8.0", 8)));
        WriteTools(release.Repository, ("Tool", 11), ("Tool-net10.0", 10), ("Tool-net8.0", 8));

        var result = await release.RunAsync();

        // The project of .NET 10 moved, and that of .NET 11 has no version at the base to compare with. The project files changed, which is a patch change.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("declares the version");
    }

    [Test]
    [Arguments("src/Tool/Tool.csproj")]
    [Arguments("src/Tool-net8.0/Tool-net8.0.csproj")]
    [Arguments("src/Tool-net10.0/Tool-net10.0.csproj")]
    public async Task Run_When_TheProjectFileOfOneOfTheProjectsWithOneIdChanged_Then_BumpShouldBePatch(string projectPath)
    {
        using var release = new Release(setUp: x => WriteTools(x, ("Tool", 11), ("Tool-net10.0", 10), ("Tool-net8.0", 8)));
        release.Repository.Write(projectPath, File.ReadAllText(release.Repository.GetPath(projectPath)).Replace("<PackAsTool>", "<InvariantGlobalization>true</InvariantGlobalization><PackAsTool>"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain($"PA09 patch: The project file changed. (Shop.Tool.dll, net10.0, net11.0, net8.0) at {projectPath}");
    }

    [Test]
    public async Task Run_When_SeveralLibrariesPackOneId_Then_ANoteShouldTellTheOneThatIsCompared()
    {
        const string properties = "<PackageId>Shop</PackageId>";
        using var release = new Release(setUp: x =>
        {
            x.Write("src/Shop-net8.0/Shop-net8.0.csproj", Release.Library(properties, "<Compile Include=\"..\\Shop\\*.cs\" />", "net8.0", "0.9.0"));
        });
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync("src", true, "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("2 projects pack Shop, and the API, the dependencies and the files are only compared for src/Shop").And.NotContain("declares the version");
    }

    [Test]
    public async Task Run_When_TheBumpOfAHotfixIsAboveTheMaximum_Then_ExitCodeShouldBeTwoWithWhatRaisedIt()
    {
        using var release = new Release();
        release.Repository.Write("src/Shop/Customer.cs", "namespace Shop;\n\npublic class Customer { }\n");
        release.Repository.Write(LibraryProjectPath, Release.Library(version: "2.0.0"));

        // A hotfix can only be a patch, which a pipeline asks for with the maximum.
        var result = await release.RunAsync("src", true, "--max-bump", "patch");

        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("  MI03 minor: The class 'Shop.Customer' was added. (Shop.dll, net10.0) at src/Shop/Customer.cs(3)")
            .And.Contain("Sundew.ChangeAnalysis.Versioning : error SVA1002: The changes need a major bump, and --max-bump patch allows at most a patch bump: MI03 Shop at src/Shop/Customer.cs(3): The class 'Shop.Customer' was added; Shop declares the version 2.0.0, a major bump from 1.0.0.")
            .And.NotContain("SVA1001");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("bump").GetString().Should().Be("major");
        resultFile.RootElement.GetProperty("maxBump").GetString().Should().Be("patch");
        resultFile.RootElement.GetProperty("bumpAllowed").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task Run_When_TheBumpOfAHotfixIsAtTheMaximum_Then_TheRunShouldSucceed()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync("src", true, "--max-bump", "patch");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().NotContain("SVA1002");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("maxBump").GetString().Should().Be("patch");
        resultFile.RootElement.GetProperty("bumpAllowed").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task Run_When_TheProjectDeclaresNoVersionBelowOne_Then_TheDefaultVersionOfTheSdkShouldNotRaiseTheBump()
    {
        using var release = new Release(tagName: "v.0.3.0", version: null);
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        // The SDK evaluates the version of a project that declares none as 1.0.0, on both sides, which is no bump that the project declares.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().NotContain("declares the version").And.NotContain("The next version");
    }

    [Test]
    public async Task Run_When_TheSolutionDidNotExistAtTheRelease_Then_ItsProjectsThatWereThereShouldBeComparedWithANote()
    {
        // Shop.Money is packable and outside of the solution, which it was not part of at the release either.
        using var release = new Release(withMoney: true);
        release.Repository.Write("Shop.slnx", "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"src/Shop/Shop.csproj\" />\n  </Folder>\n  <Project Path=\"tests/Shop.Tests/Shop.Tests.csproj\" />\n</Solution>\n");
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync(projectsPath: "Shop.slnx");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("Shop.slnx was not there at v.1.0.0").And.Contain("so the projects at the base are those of it that were there then").And.NotContain("MA51");
    }

    [Test]
    public async Task Run_When_TheSolutionWasMovedToTheXmlFormat_Then_TheProjectsOfTheOldSolutionShouldBeTheBase()
    {
        using var release = new Release(withMoney: true, solution: "Shop.sln");
        release.Repository.Delete("Shop.sln");
        release.Repository.Write("Shop.slnx", "<Solution>\n  <Project Path=\"src/Shop/Shop.csproj\" />\n</Solution>\n");
        release.Repository.Delete("src/Shop.Money/Shop.Money.csproj");
        release.Repository.Delete("src/Shop.Money/Amount.cs");

        var result = await release.RunAsync(projectsPath: "Shop.slnx");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("the projects at the base are those of Shop.sln").And.Contain("  MA51 major: Shop.Money was removed");
    }

    [Test]
    public async Task Run_When_ThereIsNoRelease_Then_EveryPackedProjectShouldBeAFirstRelease()
    {
        using var release = new Release(tag: false);

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("No tag that matches 'v.*'").And.Contain("Shop was not packed at the base, so it has no level: it is a first release.");
    }

    [Test]
    public async Task Run_When_AProjectCannotBeEvaluated_Then_ExitCodeShouldBeOneWithTheProject()
    {
        using var release = new Release();
        release.Repository.Write(LibraryProjectPath, "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SVA1001:").And.Contain("Shop.csproj");
    }

    [Test]
    [Arguments("src/Shop/Shop.csproj", "10.6.2", "notes.txt", "none")]
    [Arguments("src/Shop/Shop.csproj", "10.6.2", "src/Shop/Order.cs", "major")]
    [Arguments("src/Shop-net8.0/Shop-net8.0.csproj", "8.6.2", "notes.txt", "none")]
    [Arguments("src/Shop-net8.0/Shop-net8.0.csproj", "8.6.2", "src/Shop/Order.cs", "patch")]
    public async Task Run_When_SeveralLibrariesPackOneId_Then_TheOneThatPackedTheReleaseShouldBeComparedWithIt(string projectPath, string version, string changedPath, string expectedBump)
    {
        using var release = await PackLibrariesWithOneIdAsync(projectPath, version, $"v.{version}");
        release.Repository.Write(changedPath, changedPath == OrderPath ? OrderOfDotnet10.Replace("public int Ten()", "public int Eleven()") : "Notes.\n");

        var result = await release.RunAsync();

        // Only the library of .NET 10 has the member.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine, result.Error);
        result.Error.Should().Contain($"are only compared for {projectPath}.").And.NotContain("was not compared");
    }

    [Test]
    public async Task Run_When_ItIsNotKnownWhichOfSeveralLibrariesPackedTheRelease_Then_ItsApiShouldNotBeCompared()
    {
        // The version of the release is that of neither project, and the first one of them does not have the framework of the package.
        using var release = await PackLibrariesWithOneIdAsync(LibraryProjectPath, "11.0.0", "v.11.0.0");
        release.Repository.Write("notes.txt", "Notes.\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("The public API was not compared: several projects pack Shop, and the one that packed 11.0.0 is not known");
    }

    [Test]
    public async Task Run_When_TheProjectsWithOneIdDoNotNameTheVersionOfTheirPlatform_Then_TheApiShouldBeComparedWithTheRelease()
    {
        // The projects declare no versions, so only the frameworks tell which of them packed the release, whose folder is that of net10.0-windows7.0.
        using var release = new Release(tag: false, version: null, targetFrameworks: "net10.0-windows", order: OrderOfDotnet10, setUp: x => x.Write("src/Shop.Old/Shop.Old.csproj", Release.Library("<PackageId>Shop</PackageId><AssemblyName>Shop</AssemblyName>", "<Compile Include=\"..\\Shop\\*.cs\" />", "net8.0-windows", null)));
        release.Repository.Git("tag", "v.10.6.2");
        await PackAsync(release, "src/Shop.Old/Shop.Old.csproj", "10.6.2", release.FeedPath);
        release.Repository.Write(OrderPath, OrderOfDotnet10.Replace("public int Count()", "public int Sum()"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("are only compared for src/Shop.Old/Shop.Old.csproj.").And.NotContain("was not compared");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Run_When_TheProjectsWithOneIdHadNoVersionsOfTheirOwn_Then_TheDeclaredVersionShouldBeComparedWithTheRelease(bool isAdded)
    {
        // The version of the release was set by its build.
        using var release = new Release(tagName: "v.3.2.0", setUp: x =>
        {
            WriteTools(x);
            x.Write("src/Tool/Tool.csproj", Tool("net10.0", null));
            if (!isAdded)
            {
                x.Write("src/Tool-net8.0/Tool-net8.0.csproj", Tool("net8.0", null));
            }
        });
        release.Repository.Write("src/Tool/Tool.csproj", Tool("net10.0", "3.3.0"));
        if (isAdded)
        {
            release.Repository.Write("src/Tool-net8.0/Tool-net8.0.csproj", Tool("net8.0", "3.3.0"));
        }
        else
        {
            release.Repository.Delete("src/Tool-net8.0/Tool-net8.0.csproj");
        }

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Tool declares the version 3.3.0, which is a minor bump from 3.2.0");
    }

    [Test]
    public async Task Run_When_AProjectReferencesOneOfSeveralLibrariesWithOneIdWithoutARelease_Then_ItsDependencyShouldNotBeRaised()
    {
        using var release = new Release(tag: false, version: "10.6.2", setUp: x =>
        {
            x.Write("src/Shop-net8.0/Shop-net8.0.csproj", LibraryOfDotnet8);
            x.Write("src/Client/Client.csproj", Release.Library(items: "<ProjectReference Include=\"..\\Shop\\Shop.csproj\" />"));
            x.Write("src/Client/Client.cs", "namespace Client;\n\npublic class Orders { }\n");
        });
        release.Repository.Write("notes.txt", "Notes.\n");

        var result = await release.RunAsync("src", true, "--since", "HEAD~1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("was raised");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Run_When_TheProjectsWithOneIdAreJoinedOrSplit_Then_TheDeclaredVersionShouldBeComparedWithTheRelease(bool areJoined)
    {
        void WriteJoined(TemporaryRepository repository, string version) => repository.Write("src/Tool/Tool.csproj", Tool("net8.0;net10.0", version));
        using var release = new Release(tagName: areJoined ? "v.10.0.0" : "v.3.0.0", setUp: x =>
        {
            if (areJoined)
            {
                WriteTools(x, "0.0", ("Tool-net10.0", 10), ("Tool-net8.0", 8));
            }
            else
            {
                WriteTools(x);
                WriteJoined(x, "3.0.0");
            }
        });
        if (areJoined)
        {
            release.Repository.Delete("src/Tool-net10.0/Tool-net10.0.csproj");
            release.Repository.Delete("src/Tool-net8.0/Tool-net8.0.csproj");
            WriteJoined(release.Repository, "11.0.0");
        }
        else
        {
            release.Repository.Delete("src/Tool/Tool.csproj");
            WriteTools(release.Repository, "0.0", ("Tool-net10.0", 10), ("Tool-net8.0", 8));
        }

        var result = await release.RunAsync();

        // None of the projects has the frameworks or the path of one at the base.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain(areJoined ? "Shop.Tool declares the version 11.0.0, which is a major bump from 10.0.0" : "Shop.Tool declares the version 10.0.0, which is a major bump from 3.0.0");
    }

    [Test]
    public async Task Run_When_PackagesOfABuildAreGivenWithSeveralLibrariesOfOneId_Then_NoneShouldBeToldAsTheOneThatIsCompared()
    {
        using var release = await PackLibrariesWithOneIdAsync(LibraryProjectPath, "10.6.2", "v.10.6.2");
        release.Repository.Write("notes.txt", "Notes.\n");
        await release.PrepareAsync();
        using var packages = new TemporaryDirectory();
        await PackAsync(release, LibraryProjectPath, "10.6.3", packages.Path);

        var result = await release.RunToolAsync("src", "--packages", packages.Path);

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().NotContain("projects pack Shop");
    }

    private static async Task<Release> PackLibrariesWithOneIdAsync(string projectPath, string version, string tagName)
    {
        // Two libraries with one id and versions of their own, of which only one was packed for the release.
        var release = new Release(tag: false, version: "10.6.2", order: OrderOfDotnet10, setUp: x => x.Write("src/Shop-net8.0/Shop-net8.0.csproj", LibraryOfDotnet8));
        release.Repository.Git("tag", tagName);
        await PackAsync(release, projectPath, version, release.FeedPath);
        return release;
    }

    private static async Task PackAsync(Release release, string projectPath, string version, string outputPath)
    {
        var pack = await DotnetCommand.RunAsync(release.Repository.Path, release.GlobalPackagesPath, "pack", release.Repository.GetPath(projectPath), "-c", "Release", "-o", outputPath, $"-p:Version={version}");
        pack.ExitCode.Should().Be(0, pack.Output + pack.Error);
    }

    private static string Tool(string targetFrameworks, string? version)
    {
        return Release.Library("<OutputType>Exe</OutputType><AssemblyName>Shop.Tool</AssemblyName><PackAsTool>true</PackAsTool><ToolCommandName>shop</ToolCommandName>", "<Compile Include=\"..\\..\\shared\\*.cs\" />", targetFrameworks, version);
    }

    private static void WriteTools(TemporaryRepository repository, params (string Folder, int Runtime)[] tools)
    {
        WriteTools(repository, "6.2", tools);
    }

    private static void WriteTools(TemporaryRepository repository, string version, params (string Folder, int Runtime)[] tools)
    {
        // A .NET tool with a project for each version of .NET, whose versions start with that of .NET, and which share the sources outside of their folders.
        repository.Write("shared/Program.cs", "namespace Shop.Tool;\n\npublic static class Program\n{\n    public static void Main() { }\n}\n");
        foreach (var (folder, runtime) in tools)
        {
            repository.Write($"src/{folder}/{folder}.csproj", Tool($"net{runtime}.0", $"{runtime}.{version}"));
        }
    }
}
