// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitFixture.cs" company="Sundews">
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
/// Tests the sva tool on a git repository with a release: the packages of the release come from a NuGet source of the repository,
/// and the changes since its tag tell what changed without changing the API.
/// </summary>
public class GitFixture
{
    private const string OrderPath = "Shop/Order.cs";
    private const string Order = "namespace Shop;\n\npublic class Order\n{\n    public void Send() { }\n\n    public void Cancel() { }\n}\n";

    [Test]
    public async Task Run_When_OnlyACommentChangedSinceTheRelease_Then_LevelShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { } // Sends the order."));

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain($"The changes since v.1.0.0 ({release.Commit[..7]}): 1 changed file.")
            .And.Contain("Shop 1.0.1 against 1.0.0: no change that the comparison sees; the version declares a patch change.")
            .And.Contain("  NO01 none: Only whitespace, comments, or code that the preprocessor symbols of the build leave out changed. (Shop.dll, net10.0) at Shop/Order.cs");
    }

    [Test]
    public async Task Run_When_ABodyChangedSinceTheRelease_Then_LevelShouldBePatchAtTheLineOfTheMethod()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1", "--check");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA01 patch: The method 'Shop.Order.Send' changed, and the public API shows no difference for it. (Shop.dll, net10.0) at Shop/Order.cs(5)");
    }

    [Test]
    public async Task Run_When_AMemberWasRemovedSinceTheRelease_Then_LevelShouldBeMajorAtTheLineItHad()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));
        release.Repository.Commit("Removed Cancel");

        var result = await release.RunAsync("1.0.1", "--check");

        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Shop/Order.cs(7) before the change")
            .And.Contain("error SVA1002: The version 1.0.1 of Shop declares a patch change against 1.0.0, and its changes need a major change: raise the version to 2.0.")
            .And.NotContain("PA02");
    }

    [Test]
    public async Task Run_When_FilesOutsideTheProjectsChanged_Then_TheyShouldBeNoChange()
    {
        using var release = new Release();
        release.Repository.Write("Shop.Tests/OrderFixture.cs", "public class OrderFixture { }");
        release.Repository.Write("Shop.Tests/Shop.Tests.csproj", "<Project />");

        var result = await release.RunAsync("1.0.0");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("2 changed files are not shipped by any of the packages, which is no change (NO02): Shop.Tests/OrderFixture.cs, Shop.Tests/Shop.Tests.csproj.");
    }

    [Test]
    public async Task Run_When_APackageWasAddedSinceTheRelease_Then_ItShouldBeAFirstRelease()
    {
        using var release = new Release();
        release.Repository.Write("Billing/Billing.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var invoicePath = release.Repository.Write("Billing/Invoice.cs", "namespace Billing;\n\npublic class Invoice { }\n");
        new SamplePackage("Billing", "1.0.1").WithSources("net10.0", [invoicePath]).Write(release.PackagesPath);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Billing 1.0.1 has no package in the baseline, so it has no level: it is a first release.");
    }

    [Test]
    public async Task Run_When_ThePackagesOfTheReleaseAreNotFound_Then_ExitCodeShouldBeOne()
    {
        using var release = new Release(publish: false);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain($"error SVA1001: The packages of v.1.0.0 ({release.Commit[..7]}) are not found: Shop 1.0.0 is in neither the global packages folder nor the NuGet sources of the repository (release). Give them with --baseline, or compare with the sources with --base sources.");
    }

    [Test]
    public async Task Run_When_TheLatestTagIsAPrerelease_Then_TheBaseShouldBeTheLastRelease()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));
        release.Repository.Commit("Prerelease");
        release.Repository.Git("tag", "v.1.0.1-beta.1");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain($"The changes since v.1.0.0 ({release.Commit[..7]}): 1 changed file.");
    }

    [Test]
    public async Task Run_When_TheBaseHasNoVersion_Then_ThePackagesShouldBeComparedWithTheirSourcesUnlessTheBaselineIsGiven()
    {
        using var release = new Release();

        var withoutBaseline = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--check");
        var withBaseline = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--baseline", release.FeedPath);
        var asRelease = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--base", "release");

        withoutBaseline.ExitCode.Should().Be(0, withoutBaseline.Error);
        withoutBaseline.Output.Should().Be("none" + Environment.NewLine);
        withoutBaseline.Error.Should().Contain($"Shop 1.0.1 against the sources of HEAD ({release.Commit[..7]}): no change that the comparison sees.")
            .And.Contain("warning SVA1003: The base HEAD (").And.Contain("has no version in its name, so the versions of the packages are not checked.");
        withBaseline.ExitCode.Should().Be(0, withBaseline.Error);
        withBaseline.Output.Should().Be("none" + Environment.NewLine);
        asRelease.ExitCode.Should().Be(1);
        asRelease.Error.Should().Contain("has no version in its name, so which packages consumers have is not known");
    }

    [Test]
    public async Task Run_When_AMemberWasRemovedSinceACommitWithoutARelease_Then_TheSourcesShouldTellThatItIsMajor()
    {
        using var release = new Release(publish: false);
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty).Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1", "--since", "main");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain($"Shop 1.0.1 against the sources of main ({release.Commit[..7]}): major changes.")
            .And.Contain("  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Shop/Order.cs(7) before the change")
            .And.Contain("  PA01 patch: The method 'Shop.Order.Send' changed, and the public API shows no difference for it. (Shop.dll, net10.0) at Shop/Order.cs(5)");
    }

    [Test]
    public async Task Run_When_TheBaseHasNoVersionAndTheChangesAreMajor_Then_TheCheckShouldNotFail()
    {
        using var release = new Release(publish: false);
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));

        var result = await release.RunAsync("1.0.1", "--since", "main", "--check");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("so the versions of the packages are not checked.").And.NotContain("SVA1002");
    }

    [Test]
    public async Task Run_When_ThePackagesAreComparedWithTheirSources_Then_ANewPackageWithoutAssembliesShouldBeAFirstReleaseAndBuildFilesShouldSayHowTheSourcesAreCompiled()
    {
        using var release = new Release(publish: false);
        release.Repository.Write("Shop.Templates/Shop.Templates.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        new SamplePackage("Shop.Templates", "1.0.1").WithFile("content/Order.cs.pp", "namespace $rootnamespace$;").Write(release.PackagesPath);
        release.Repository.Write("eng/Versions.props", "<Project />");

        var result = await release.RunAsync("1.0.1", "--since", "main");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Shop.Templates 1.0.1 has no package in the baseline, so it has no level: it is a first release.")
            .And.Contain("The build file eng/Versions.props changed, which is in the directory of no project, so it is taken to be one that the shipped projects import, and Shop 1.0.1 is taken to be built with it: the sources at the base are compiled with the projects as they are now, so what it changes is not analyzed.");
    }

    [Test]
    public async Task Run_When_TheSourcesOfAReleaseAreTheBase_Then_TheVersionShouldBeCheckedAgainstItsTag()
    {
        using var release = new Release(publish: false);
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));

        var result = await release.RunAsync("1.0.1", "--base", "sources", "--check", "--result", resultPath);

        result.ExitCode.Should().Be(2, result.Error);
        result.Error.Should().Contain($"Shop 1.0.1 against the sources of v.1.0.0 ({release.Commit[..7]}): major changes; the version declares a patch change.")
            .And.Contain("error SVA1002: The version 1.0.1 of Shop declares a patch change against 1.0.0, and its changes need a major change: raise the version to 2.0.");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        var package = document.RootElement.GetProperty("packages").EnumerateArray().Single();
        package.GetProperty("base").GetString().Should().Be("sources");
        package.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
    }

    [Test]
    public async Task Run_When_TheBaseIsGivenWithTheBaseline_Then_ExitCodeShouldBeOne()
    {
        using var release = new Release();

        var result = await release.RunAsync("1.0.1", "--base", "sources", "--baseline", release.FeedPath);

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("The options '--base' and '--baseline' cannot be given together");
    }

    [Test]
    public async Task Run_When_ResultIsAsked_Then_FileShouldHaveTheBaseAndTheLocationsOfTheFindings()
    {
        using var release = new Release();
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));

        var result = await release.RunAsync("2.0.0", "--result", resultPath);

        result.ExitCode.Should().Be(0, result.Error);
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        var root = document.RootElement;
        root.GetProperty("base").GetProperty("name").GetString().Should().Be("v.1.0.0");
        root.GetProperty("base").GetProperty("commit").GetString().Should().Be(release.Commit);
        var finding = root.GetProperty("packages").EnumerateArray().Single().GetProperty("findings").EnumerateArray().Single();
        finding.GetProperty("rule").GetString().Should().Be("MA18");
        var location = finding.GetProperty("location");
        location.GetProperty("path").GetString().Should().Be(OrderPath);
        location.GetProperty("line").GetInt32().Should().Be(7);
        location.GetProperty("isBeforeChange").GetBoolean().Should().BeTrue();
        root.GetProperty("unshippedFiles").GetArrayLength().Should().Be(0);
        root.GetProperty("unanalyzedFiles").GetArrayLength().Should().Be(0);
    }

    [Test]
    public async Task Run_When_TheBaseIsARevisionWithANumber_Then_ItShouldNotBeTakenForTheVersionOfARelease()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));
        release.Repository.Commit("Changed Send");

        var asSources = await release.RunAsync("1.0.1", "--since", "HEAD~1");
        var asRelease = await release.RunAsync("1.0.1", "--since", "HEAD~1", "--base", "release");

        asSources.ExitCode.Should().Be(0, asSources.Error);
        asSources.Error.Should().Contain("Shop 1.0.1 against the sources of HEAD~1 (");
        asRelease.ExitCode.Should().Be(1);
        asRelease.Error.Should().Contain("The base HEAD~1 (").And.Contain("has no version in its name");
    }

    [Test]
    public async Task Run_When_ThePrefixOfTheTagHasANumber_Then_TheVersionShouldBeWhatFollowsIt()
    {
        using var release = new Release();
        release.Repository.Git("tag", "Shop2-v1.0.0");

        var result = await release.RunAsync("1.0.1", "--since", "tag:Shop2-v*");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Shop 1.0.1 against 1.0.0:");
    }

    [Test]
    public async Task Run_When_ThePackagesAreWrittenIntoTheRootOfTheRepository_Then_TheSourcesShouldStillBeCompared()
    {
        using var release = new Release();
        release.PackagesPath = release.Repository.Path;
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain($"The changes since v.1.0.0 ({release.Commit[..7]}): 1 changed file.")
            .And.Contain("  PA01 patch: The method 'Shop.Order.Send' changed");
    }

    [Test]
    public async Task Run_When_APackageWithoutAssembliesWasAdded_Then_ItShouldBeAFirstRelease()
    {
        using var release = new Release();
        new SamplePackage("Shop.Templates", "1.0.1").WithFile("content/Order.cs.pp", "namespace $rootnamespace$;").Write(release.PackagesPath);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain($"warning SVA1003: Shop.Templates is in neither the global packages folder nor the NuGet sources of the repository (release), and no project of it is known to have been there at v.1.0.0 ({release.Commit[..7]}), so it is taken to be new since then.")
            .And.Contain("Shop.Templates 1.0.1 has no package in the baseline, so it has no level: it is a first release.");
    }

    [Test]
    public async Task Run_When_TheNuGetConfigIsNotValid_Then_ExitCodeShouldBeOne()
    {
        using var release = new Release();
        release.Repository.Write("NuGet.Config", "<configuration><packageSources>");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("error SVA1001: The NuGet settings for '").And.Contain("' could not be read:");
    }

    [Test]
    public async Task Run_When_TheNuGetConfigIsBesideTheProject_Then_ItsSourcesShouldBeUsed()
    {
        using var release = new Release();
        release.Repository.Write("NuGet.Config", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n  </packageSources>\n  <packageSourceMapping>\n    <clear />\n  </packageSourceMapping>\n</configuration>\n");
        release.Repository.Write("Shop/NuGet.Config", $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <add key=\"shop\" value=\"{release.FeedPath}\" />\n  </packageSources>\n</configuration>\n");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Shop 1.0.1 against 1.0.0:");
    }

    [Test]
    public async Task Run_When_ABuildFileThatTheProjectsCanImportChanged_Then_LevelShouldBePatchWithANote()
    {
        using var release = new Release();
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        release.Repository.Write("eng/Versions.props", "<Project />");

        var result = await release.RunAsync("1.0.1", "--result", resultPath);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA09 patch: A build file that the projects can import changed. (Shop.dll, net10.0) at eng/Versions.props")
            .And.Contain("warning SVA1003: The build file eng/Versions.props changed, which is in the directory of no project, so it is taken to be one that the shipped projects import");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("notes").EnumerateArray().Should().ContainSingle().Which.GetString().Should().StartWith("The build file eng/Versions.props changed");
    }

    [Test]
    public async Task Run_When_TheResultCannotBeWritten_Then_ExitCodeShouldBeOneAfterTheLevel()
    {
        using var release = new Release();
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        Directory.CreateDirectory(resultPath);

        var result = await release.RunAsync("1.0.1", "--result", resultPath);

        result.ExitCode.Should().Be(1);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain($"error SVA1001: The result could not be written to '{resultPath}':");
    }

    [Test]
    public async Task Run_When_EverySourceOfAProjectThatWasReleasedWasReplacedAndItsReleaseIsNotFound_Then_ExitCodeShouldBeOne()
    {
        using var release = new Release(publish: false);
        release.Repository.Delete(OrderPath);
        release.Repository.Write("Shop/Calculator.cs", "namespace Shop;\n\npublic class Calculator { }\n");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("are not found: Shop 1.0.0 is in neither the global packages folder nor the NuGet sources of the repository");
    }

    [Test]
    public async Task Run_When_ProjectsHaveTheirOwnNuGetConfig_Then_EachPackageShouldBeFoundInTheSourcesOfItsProject()
    {
        using var release = new Release(publish: false);
        var billingFeedPath = Path.Combine(Path.GetDirectoryName(release.FeedPath)!, "billing-feed");
        Directory.CreateDirectory(billingFeedPath);
        release.Repository.Write("Shop/NuGet.Config", $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key=\"shop\" value=\"{release.FeedPath}\" />\n  </packageSources>\n</configuration>\n");
        release.Repository.Write("NuGet.Config", $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n    <add key=\"billing\" value=\"{billingFeedPath}\" />\n  </packageSources>\n  <packageSourceMapping>\n    <clear />\n  </packageSourceMapping>\n</configuration>\n");
        release.Repository.Write("Billing/Billing.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var invoicePath = release.Repository.Write("Billing/Invoice.cs", "namespace Billing;\n\npublic class Invoice { }\n");
        var commit = release.Repository.Commit("Billing");
        release.Repository.Git("tag", "-f", "v.1.0.0");
        new SamplePackage("Shop", "1.0.0").WithSources("net10.0", [release.Repository.GetPath(OrderPath)]).Write(release.FeedPath, commit);
        new SamplePackage("Billing", "1.0.0").WithSources("net10.0", [invoicePath]).Write(billingFeedPath, commit);
        new SamplePackage("Billing", "1.0.1").WithSources("net10.0", [invoicePath]).Write(release.PackagesPath, commit);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Shop 1.0.1 against 1.0.0:").And.Contain("Billing 1.0.1 against 1.0.0:");
    }

    [Test]
    public async Task Run_When_TheRepositoryIsGivenThroughALink_Then_TheChangesShouldBeFound()
    {
        using var release = new Release();
        var linkPath = Path.Combine(Path.GetDirectoryName(release.Repository.Path)!, "link-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateSymbolicLink(linkPath, release.Repository.Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Skip.Test($"A symbolic link cannot be created: {exception.Message}");
        }

        try
        {
            release.RepositoryArgument = linkPath;
            release.PackagesPath = Path.Combine(linkPath, "artifacts");
            release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

            var result = await release.RunAsync("1.0.1");

            result.ExitCode.Should().Be(0, result.Error);
            result.Output.Should().Be("patch" + Environment.NewLine);
            result.Error.Should().Contain("1 changed file.").And.Contain("  PA01 patch: The method 'Shop.Order.Send' changed");
        }
        finally
        {
            Directory.Delete(linkPath);
        }
    }

    /// <summary>
    /// A repository with a project, whose release is tagged v.1.0.0 and whose package is in a NuGet source of the repository.
    /// </summary>
    private sealed class Release : IDisposable
    {
        private readonly TemporaryDirectory directory = new();

        public Release(bool publish = true)
        {
            this.FeedPath = this.directory.Create("feed");
            this.PackagesPath = this.directory.Create("packages");
            this.GlobalPackagesPath = this.directory.Create("global");
            this.Repository = new TemporaryRepository();
            this.Repository.Write("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            var orderPath = this.Repository.Write(OrderPath, Order);
            this.Repository.Write(
                "NuGet.Config",
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="release" value="{this.FeedPath}" />
                  </packageSources>
                  <packageSourceMapping>
                    <clear />
                  </packageSourceMapping>
                </configuration>
                """);
            this.Commit = this.Repository.Commit("Release");
            this.Repository.Git("tag", "v.1.0.0");
            if (publish)
            {
                new SamplePackage("Shop", "1.0.0").WithSources("net10.0", [orderPath]).Write(this.FeedPath, this.Commit);
            }
        }

        public TemporaryRepository Repository { get; }

        public string Commit { get; }

        public string FeedPath { get; }

        public string PackagesPath { get; set; }

        public string? RepositoryArgument { get; set; }

        public string GlobalPackagesPath { get; }

        public Task<ToolResult> RunAsync(string version, params string[] arguments)
        {
            // The package of the build is compiled from the files as they are now.
            var sources = Directory.GetFiles(this.Repository.GetPath("Shop"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
            Directory.CreateDirectory(this.PackagesPath);
            foreach (var extension in new[] { ".nupkg", ".snupkg" })
            {
                File.Delete(Path.Combine(this.PackagesPath, $"Shop.{version}{extension}"));
            }

            new SamplePackage("Shop", version).WithSources("net10.0", sources).Write(this.PackagesPath);
            return ToolRunner.RunAsync(this.GlobalPackagesPath, ["--packages", this.PackagesPath, "--repository", this.RepositoryArgument ?? this.Repository.Path, .. arguments]);
        }

        public void Dispose()
        {
            this.Repository.Dispose();
            this.directory.Dispose();
        }
    }
}
