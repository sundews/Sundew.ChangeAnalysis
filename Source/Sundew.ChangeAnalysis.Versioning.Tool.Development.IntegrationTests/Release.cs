// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Release.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Sundew.ChangeAnalysis.Git.Development.IntegrationTests;
using Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// A repository with a packable library and a test project, whose release is tagged v.1.0.0 and packed into the feed of the repository. The tool evaluates the projects, which are restored before it runs.
/// </summary>
internal sealed class Release : IDisposable
{
    public const string LibraryProjectPath = "src/Shop/Shop.csproj";
    public const string OrderPath = "src/Shop/Order.cs";
    public const string Order = "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n}\n";

    private readonly TemporaryDirectory directory = new();

    public Release(bool withMoney = false, string targetFrameworks = "net10.0", string? centralPackages = null, bool packsReadme = false, bool tag = true, string tagName = "v.1.0.0", string? version = "1.0.0", string order = Order, string? solution = null, Action<TemporaryRepository>? setUp = null, string items = "", bool isNuGetConfigAboveRepository = false)
    {
        this.Repository = new TemporaryRepository(folder: isNuGetConfigAboveRepository ? "repository" : null);
        this.ResultFilePath = Path.Combine(this.directory.Path, "result.json");
        this.FeedPath = this.directory.Create("feed");
        this.GlobalPackagesPath = this.directory.Create("global");

        // MSBuild looks for these files in the folders above the repository as well, which the root of the repository stops. The packages come from the feed only.
        this.Repository.Write("Directory.Build.props", "<Project />\n");
        this.Repository.Write("Directory.Build.targets", "<Project />\n");
        this.Repository.Write(".gitignore", "bin/\nobj/\n");
        if (isNuGetConfigAboveRepository)
        {
            // The folder of the repository is the only one in its temporary directory, so the NuGet.Config above it applies to it alone.
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(this.Repository.Path)!, "NuGet.Config"), NuGetConfig(this.FeedPath));
        }
        else
        {
            this.Repository.Write("NuGet.Config", NuGetConfig(this.FeedPath));
        }

        if (centralPackages != null)
        {
            this.Repository.Write("Directory.Packages.props", CentralPackages(centralPackages));
            new SamplePackage("Newtonsoft.Json", "12.0.3").WithAssembly("netstandard2.0", "namespace Newtonsoft.Json { public static class JsonConvert { } }").Write(this.FeedPath);
            new SamplePackage("Newtonsoft.Json", "13.0.3").WithAssembly("netstandard2.0", "namespace Newtonsoft.Json { public static class JsonConvert { } }").Write(this.FeedPath);
        }

        var properties = packsReadme ? "<PackageReadmeFile>README.md</PackageReadmeFile>" : string.Empty;
        items += (centralPackages != null ? "<PackageReference Include=\"Newtonsoft.Json\" />" : string.Empty) + (packsReadme ? "<None Include=\"README.md\" Pack=\"true\" PackagePath=\"\\\" />" : string.Empty);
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

        setUp?.Invoke(this.Repository);
        this.Repository.Commit("Release");
        if (tag)
        {
            this.Repository.Git("tag", tagName);

            // The release, packed from the tag with the version in its name, as the pipeline of the release packed it.
            var releaseVersion = tagName["v.".Length..];
            foreach (var project in this.GetLibraryProjects())
            {
                var pack = DotnetCommand.RunAsync(this.Repository.Path, this.GlobalPackagesPath, "pack", project, "-c", "Release", "-o", this.FeedPath, $"-p:Version={releaseVersion}").GetAwaiter().GetResult();
                if (pack.ExitCode != 0)
                {
                    throw new InvalidOperationException($"The release could not be packed: {pack.Output}{pack.Error}");
                }
            }
        }
    }

    public TemporaryRepository Repository { get; }

    public string ResultFilePath { get; }

    public string FeedPath { get; }

    public string GlobalPackagesPath { get; }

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

    public static string NuGetConfig(string feedPath)
    {
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="release" value="{feedPath}" />
              </packageSources>
              <packageSourceMapping>
                <clear />
              </packageSourceMapping>
            </configuration>

            """;
    }

    public async Task<ToolResult> RunAsync(string projectsPath = "src", bool restores = true, params string[] arguments)
    {
        await this.PrepareAsync(restores).ConfigureAwait(false);
        return await this.RunToolAsync(projectsPath, arguments).ConfigureAwait(false);
    }

    public async Task PrepareAsync(bool restores = true)
    {
        // Changes are committed, so that what is compared is what a build of the commit would pack.
        if (this.Repository.Git("status", "--porcelain").Trim().Length > 0)
        {
            this.Repository.Commit("Change");
        }

        // The libraries are restored as a pipeline restores them before the prediction. The test projects are not, since the feed does not have their packages, and the prediction does not compile them.
        if (restores)
        {
            foreach (var project in this.GetLibraryProjects())
            {
                await DotnetCommand.RunAsync(this.Repository.Path, this.GlobalPackagesPath, "restore", project).ConfigureAwait(false);
            }
        }
    }

    public Task<ToolResult> RunToolAsync(string projectsPath = "src", params string[] arguments)
    {
        File.Delete(this.ResultFilePath);
        return ToolRunner.RunAsync(this.GlobalPackagesPath, ["--projects", this.Repository.GetPath(projectsPath), "--repository", this.Repository.Path, "--result", this.ResultFilePath, .. arguments]);
    }

    public void Dispose()
    {
        this.Repository.Dispose();
        this.directory.Dispose();
    }

    public string[] GetLibraryProjects()
    {
        var source = this.Repository.GetPath("src");
        return Directory.Exists(source) ? [.. Directory.GetFiles(source, "*.*proj", SearchOption.AllDirectories).Where(x => x.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))] : [];
    }
}
