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
/// </summary>
public class ProjectFixture
{
    private const string LibraryProjectPath = "src/Shop/Shop.csproj";
    private const string OrderPath = "src/Shop/Order.cs";
    private const string Order = "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n}\n";
    private const string PredictionWarning = "warning SVA1003: The bump is predicted from the projects before the build";

    [Test]
    public async Task Run_When_OnlyATestProjectChanged_Then_BumpShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Write("tests/Shop.Tests/OrderTests.cs", "namespace Shop.Tests;\n\npublic class OrderTests\n{\n    public void Count() { }\n}\n");

        // The test project is among the projects, and is a test project by its reference to Microsoft.NET.Test.Sdk only, as one made from a template.
        var result = await release.RunAsync(projectsPath: ".");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("Shop against its project at v.1.0.0").And.Contain(PredictionWarning).And.NotContain("Shop.Tests against");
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
    public async Task Run_When_ABodyChanged_Then_BumpShouldBePatchWithTheApiNotCompared()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA01 patch: The method 'Shop.Order.Count' changed, and the public API is not compared before the build: sva --packages compares it after the build. (Shop.dll, net10.0) at src/Shop/Order.cs(5)")
            .And.Contain("  The public API was not compared: sva --packages compares it after the build, which tells whether these changed declarations changed it: Shop.Order.Count.")
            .And.Contain("The next version is 1.0.1.");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("prediction").GetBoolean().Should().BeTrue();
        resultFile.RootElement.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
        resultFile.RootElement.GetProperty("nextVersion").GetString().Should().Be("1.0.1");
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("base").GetString().Should().Be("project");
        package.GetProperty("apiCompared").GetBoolean().Should().BeFalse();
        package.GetProperty("changedDeclarations").EnumerateArray().Select(x => x.GetString()).Should().Equal("Shop.Order.Count");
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
        resultFile.RootElement.GetProperty("nextVersion").GetString().Should().Be("2.0.0");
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
        result.Error.Should().Contain("  MI02 minor: The dependency on Newtonsoft.Json was raised from 12.0.3 to 13.0.3, a new major version, and whether its types are in the public API is not known before the build");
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
    public async Task Run_When_TheProjectDeclaresNoVersionBelowOne_Then_TheDefaultVersionOfTheSdkShouldNotRaiseTheBump()
    {
        using var release = new Release(tagName: "v.0.3.0", version: null);
        release.Repository.Write(OrderPath, Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        // The SDK evaluates the version of a project that declares none as 1.0.0, on both sides, which is no bump that the project declares.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().NotContain("declares the version").And.Contain("The next version is 0.3.1.");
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

    /// <summary>
    /// A repository with a packable library and a test project, whose release is tagged v.1.0.0. Nothing is built: the tool evaluates the projects.
    /// </summary>
    private sealed class Release : IDisposable
    {
        private readonly TemporaryDirectory directory = new();

        public Release(bool withMoney = false, string targetFrameworks = "net10.0", string? centralPackages = null, bool packsReadme = false, bool tag = true, string tagName = "v.1.0.0", string? version = "1.0.0", string order = Order, string? solution = null)
        {
            this.Repository = new TemporaryRepository();
            this.ResultFilePath = Path.Combine(this.directory.Path, "result.json");

            // MSBuild looks for these files in the folders above the repository as well, which the root of the repository stops.
            this.Repository.Write("Directory.Build.props", "<Project />\n");
            this.Repository.Write("Directory.Build.targets", "<Project />\n");
            if (centralPackages != null)
            {
                this.Repository.Write("Directory.Packages.props", CentralPackages(centralPackages));
            }

            var properties = packsReadme ? "<PackageReadmeFile>README.md</PackageReadmeFile>" : string.Empty;
            var items = (centralPackages != null ? "<PackageReference Include=\"Newtonsoft.Json\" />" : string.Empty) + (packsReadme ? "<None Include=\"README.md\" Pack=\"true\" PackagePath=\"\\\" />" : string.Empty);
            this.Repository.Write(LibraryProjectPath, Library(properties, items, targetFrameworks, version));
            this.Repository.Write(OrderPath, order);
            if (packsReadme)
            {
                this.Repository.Write("src/Shop/README.md", "# Shop\n\nOrders.\n");
            }

            if (withMoney)
            {
                this.Repository.Write("src/Shop.Money/Shop.Money.csproj", Library());
                this.Repository.Write("src/Shop.Money/Amount.cs", "namespace Shop.Money;\n\npublic class Amount { }\n");
            }

            this.Repository.Write("tests/Shop.Tests/Shop.Tests.csproj", TestProject());
            this.Repository.Write("tests/Shop.Tests/OrderTests.cs", "namespace Shop.Tests;\n\npublic class OrderTests { }\n");
            if (solution != null)
            {
                var moneyProject = withMoney ? "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Shop.Money\", \"src\\Shop.Money\\Shop.Money.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\nEndProject\n" : string.Empty;
                this.Repository.Write(solution, "Microsoft Visual Studio Solution File, Format Version 12.00\nProject(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Shop\", \"src\\Shop\\Shop.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n" + moneyProject);
            }

            this.Repository.Commit("Release");
            if (tag)
            {
                this.Repository.Git("tag", tagName);
            }
        }

        public TemporaryRepository Repository { get; }

        public string ResultFilePath { get; }

        public static string Library(string properties = "", string items = "", string targetFrameworks = "net10.0", string? version = "1.0.0")
        {
            var targetFrameworkProperty = targetFrameworks.Contains(';') ? "TargetFrameworks" : "TargetFramework";
            var versionProperty = version == null ? string.Empty : $"<Version>{version}</Version>";
            return $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <{targetFrameworkProperty}>{targetFrameworks}</{targetFrameworkProperty}>
                    {versionProperty}
                    {properties}
                  </PropertyGroup>
                  <ItemGroup>
                    {items}
                  </ItemGroup>
                </Project>

                """;
        }

        public static string TestProject()
        {
            // As a template makes it: Microsoft.NET.Test.Sdk makes it a test project, which is not packed, once it is restored.
            return Library(items: "<PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.0.0\" /><ProjectReference Include=\"..\\..\\src\\Shop\\Shop.csproj\" />", version: null);
        }

        public static string CentralPackages(string items)
        {
            return $"""
                <Project>
                  <PropertyGroup>
                    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
                  </PropertyGroup>
                  <ItemGroup>
                    {items}
                  </ItemGroup>
                </Project>

                """;
        }

        public Task<ToolResult> RunAsync(string projectsPath = "src", params string[] arguments)
        {
            // Changes are committed, so that what is compared is what a build of the commit would pack.
            if (this.Repository.Git("status", "--porcelain").Trim().Length > 0)
            {
                this.Repository.Commit("Change");
            }

            File.Delete(this.ResultFilePath);
            return ToolRunner.RunAsync(this.directory.Create("global"), ["--projects", this.Repository.GetPath(projectsPath), "--repository", this.Repository.Path, "--result", this.ResultFilePath, .. arguments]);
        }

        public void Dispose()
        {
            this.Repository.Dispose();
            this.directory.Dispose();
        }
    }
}
