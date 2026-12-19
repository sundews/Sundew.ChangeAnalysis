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
}
