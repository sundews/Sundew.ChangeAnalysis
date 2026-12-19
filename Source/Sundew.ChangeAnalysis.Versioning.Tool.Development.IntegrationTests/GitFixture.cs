// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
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
    private const string ToolProgramPath = "Shop.Tool/Program.cs";
    private const string ToolProgram = "namespace Shop.Tool;\n\ninternal static class Program\n{\n    public static void Main() { }\n}\n";
    private const string Readme = "# Shop\n\nOrders and their prices.\n";
    private const string ToolSettings = "<DotNetCliTool Version=\"1\"><Commands><Command Name=\"shop\" EntryPoint=\"Shop.Tool.dll\" Runner=\"dotnet\" /></Commands></DotNetCliTool>";

    [Test]
    public async Task Run_When_OnlyACommentChangedSinceTheRelease_Then_LevelShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { } // Sends the order."));

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain($"The changes since v.1.0.0 ({release.Commit[..7]}): 1 changed file.")
            .And.Contain("Shop 1.0.1 against 1.0.0: no change that the comparison sees.")
            .And.Contain("  NO01 none: Only whitespace, comments, or code that the preprocessor symbols of the build leave out changed. (Shop.dll, net10.0) at Shop/Order.cs");
    }

    [Test]
    public async Task Run_When_ABodyChangedSinceTheRelease_Then_LevelShouldBePatchAtTheLineOfTheMethod()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1");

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

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Shop/Order.cs(7) before the change")
            .And.NotContain("PA02");
    }

    [Test]
    public async Task Run_When_AMemberWasRemovedSinceTheReleaseWithAPatchMaximum_Then_TheErrorShouldSayTheLineIsBeforeTheChange()
    {
        using var release = new Release();
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));
        release.Repository.Commit("Removed Cancel");

        var result = await release.RunAsync("1.0.1", "--max-bump", "patch");

        // The line of a removed member is one of the file at the release, which the error says as the findings do.
        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("error SVA1002: The changes need a major bump, and --max-bump patch allows at most a patch bump: MA18 Shop at Shop/Order.cs(7) before the change: The method 'Shop.Order.Cancel()' was removed.");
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

        // The package is released with the next version of the others, which tells consumers that there is more.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine);
        result.Error.Should().Contain("Billing 1.0.1 has no package in the baseline: it is a first release.")
            .And.Contain("  MI21 minor: Billing was added to packages that were released before, which share their version.")
            .And.Contain("Versioning: the changes are minor and need a minor bump, from 1 package compared with the baseline and 1 added package.");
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

        var withoutBaseline = await release.RunAsync("1.0.1", "--since", "commit:HEAD");
        var withBaseline = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--baseline", release.FeedPath);
        var asRelease = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--base", "release");

        withoutBaseline.ExitCode.Should().Be(0, withoutBaseline.Error);
        withoutBaseline.Output.Should().Be("none" + Environment.NewLine);
        withoutBaseline.Error.Should().Contain($"Shop 1.0.1 against the sources of HEAD ({release.Commit[..7]}): no change that the comparison sees.");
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
    public async Task Run_When_ThePackagesAreComparedWithTheirSources_Then_ANewPackageWithoutAssembliesShouldBeAFirstReleaseAndBuildFilesShouldSayHowTheSourcesAreCompiled()
    {
        using var release = new Release(publish: false);
        release.Repository.Write("Shop.Templates/Shop.Templates.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        new SamplePackage("Shop.Templates", "1.0.1").WithFile("content/Order.cs.pp", "namespace $rootnamespace$;").Write(release.PackagesPath);
        release.Repository.Write("eng/Versions.props", "<Project />");

        var result = await release.RunAsync("1.0.1", "--since", "main");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("Shop.Templates 1.0.1 has no package in the baseline: it is a first release.")
            .And.Contain("  MI21 minor: Shop.Templates was added")
            .And.Contain("The build file eng/Versions.props changed, which is in the directory of no project, so it is taken to be one that the shipped projects import, and Shop 1.0.1 is taken to be built with it: the sources at the base are compiled with the projects as they are now, so what it changes is not analyzed.");
    }

    [Test]
    public async Task Run_When_TheSourcesOfAReleaseAreTheBase_Then_TheBumpShouldBeTheOneThatTheChangesNeed()
    {
        using var release = new Release(publish: false);
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty));

        var result = await release.RunAsync("1.0.1", "--base", "sources", "--result", resultPath);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain($"Shop 1.0.1 against the sources of v.1.0.0 ({release.Commit[..7]}): major changes.");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("bump").GetString().Should().Be("major");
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
    public async Task Run_When_TheBaseIsTheCommitOfTheReleaseWithItsVersion_Then_TheResultShouldBeThatOfItsTag()
    {
        using var release = new Release();
        var resultPath = Path.Combine(release.Repository.Path, "artifacts", "versioning.json");
        release.Repository.Write(OrderPath, Order.Replace("    public void Cancel() { }\n", string.Empty).Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));
        release.Repository.Commit("Removed Cancel");

        var asTag = await release.RunAsync("1.0.1");
        var asCommit = await release.RunAsync("1.0.1", "--since", $"commit:{release.Commit}", "--base-version", "1.0.0", "--result", resultPath);

        // The commit names no release, and the version that it was released as tells which packages consumers have, as the name of its tag does.
        asTag.ExitCode.Should().Be(0, asTag.Error);
        asCommit.ExitCode.Should().Be(0, asCommit.Error);
        asCommit.Output.Should().Be(asTag.Output).And.Be("major" + Environment.NewLine);
        string[] expectedLines =
        [
            "Shop 1.0.1 against 1.0.0: major changes.",
            "  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Shop/Order.cs(7) before the change",
            "  PA01 patch: The method 'Shop.Order.Send' changed, and the public API shows no difference for it. (Shop.dll, net10.0) at Shop/Order.cs(5)",
        ];
        foreach (var line in expectedLines)
        {
            asTag.Error.Should().Contain(line);
            asCommit.Error.Should().Contain(line);
        }

        asCommit.Error.Should().NotContain("against the sources");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("bump").GetString().Should().Be("major");
        document.RootElement.GetProperty("base").GetProperty("commit").GetString().Should().Be(release.Commit);
        var package = document.RootElement.GetProperty("packages").EnumerateArray().Single();
        package.GetProperty("base").GetString().Should().Be("package");
        package.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
    }

    [Test]
    public async Task Run_When_TheBaseVersionIsGivenForATag_Then_ItShouldReplaceTheVersionInTheNameOfTheTag()
    {
        using var release = new Release();
        release.Repository.Git("tag", "v.0.9.0");

        // The package of 1.0.0 is the release, whatever the name of the tag says.
        var result = await release.RunAsync("1.0.1", "--since", "tag:v.0.9.0", "--base-version", "1.0.0");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("Shop 1.0.1 against 1.0.0: no change that the comparison sees.");
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("\"\"")]
    [Arguments("''")]
    public async Task Run_When_TheBaseVersionIsBlank_Then_ItShouldBeAsIfItWasNotGiven(string baseVersion)
    {
        using var release = new Release();

        var result = await release.RunAsync("1.0.1", "--since", "commit:HEAD", "--base-version", baseVersion);

        // Without a version, the base that a commit names is compared as its sources.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain($"Shop 1.0.1 against the sources of HEAD ({release.Commit[..7]}): no change that the comparison sees.");
    }

    [Test]
    [Arguments("next")]
    [Arguments("1.0.0.0.0")]
    [Arguments("v.1.0.0")]
    public async Task Run_When_TheBaseVersionIsNotAVersion_Then_ExitCodeShouldBeOneWithTheUsage(string baseVersion)
    {
        using var release = new Release();

        var result = await release.RunAsync("1.0.1", "--since", $"commit:{release.Commit}", "--base-version", baseVersion);

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().StartWith($"Sundew.ChangeAnalysis.Versioning : error SVA1001: The value '{baseVersion}' of '--base-version' is not a version.").And.Contain("Usage: sva --packages <path> [options]");
    }

    [Test]
    public async Task Run_When_TheBaseVersionIsGivenWithTheBaseline_Then_ExitCodeShouldBeOne()
    {
        using var release = new Release();

        var result = await release.RunAsync("1.0.1", "--since", $"commit:{release.Commit}", "--base-version", "1.0.0", "--baseline", release.FeedPath);

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("error SVA1001: The options '--base-version' and '--baseline' cannot be given together");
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
            .And.Contain("Shop.Templates 1.0.1 has no package in the baseline: it is a first release.")
            .And.Contain("  MI21 minor: Shop.Templates was added");
        result.Output.Should().Be("minor" + Environment.NewLine);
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

    [Test]
    public async Task Run_When_TheCodeOfAToolChangedSinceTheRelease_Then_LevelShouldBePatchAtItsSource()
    {
        using var release = new Release(withTool: true);
        release.Repository.Write(ToolProgramPath, ToolProgram.Replace("public static void Main() { }", "public static void Main() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1");

        // The assemblies of a tool differ in every build, so they are compared by the changes of their sources.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("Shop.Tool 1.0.1 against 1.0.0: patch changes.")
            .And.Contain("  PA01 patch: The method 'Shop.Tool.Program.Main' changed, and the public API shows no difference for it. (Shop.Tool.dll, net10.0) at Shop.Tool/Program.cs(5)")
            .And.NotContain("PA07");
    }

    [Test]
    public async Task Run_When_AToolThatBringsALibraryOfTheReleaseAlongWasAdded_Then_ItShouldBeAFirstRelease()
    {
        using var release = new Release();
        release.Repository.Write("Shop.Tool/Shop.Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var programPath = release.Repository.Write(ToolProgramPath, ToolProgram);

        // The tool runs with the library of the repository, which was released before.
        new SamplePackage("Shop.Tool", "1.0.1")
            .WithSources("net10.0", [programPath], isTool: true)
            .WithSources("net10.0", [release.Repository.GetPath(OrderPath)], assemblyName: "Shop", isTool: true)
            .WithFile("tools/net10.0/any/DotnetToolSettings.xml", ToolSettings)
            .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>")
            .Write(release.PackagesPath);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine);
        result.Error.Should().Contain("Shop.Tool 1.0.1 has no package in the baseline: it is a first release.")
            .And.Contain("  MI21 minor: Shop.Tool was added to packages that were released before, which share their version.");
    }

    [Test]
    public async Task Run_When_NothingChangedSinceTheReleaseOfATool_Then_LevelShouldBeNone()
    {
        using var release = new Release(withTool: true);

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("Shop.Tool 1.0.1 against 1.0.0: no change that the comparison sees.").And.NotContain("PA07");
    }

    [Test]
    public async Task Run_When_TheCodeOfAToolChangedAndTheBaseIsItsSources_Then_LevelShouldBePatch()
    {
        using var release = new Release(publish: false, withTool: true);
        release.Repository.Write(ToolProgramPath, ToolProgram.Replace("public static void Main() { }", "public static void Main() { System.Console.WriteLine(); }"));

        var result = await release.RunAsync("1.0.1", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA01 patch: The method 'Shop.Tool.Program.Main' changed, and the public API shows no difference for it. (Shop.Tool.dll, net10.0) at Shop.Tool/Program.cs(5)")
            .And.NotContain("NO02");
    }

    [Test]
    [Arguments("release")]
    [Arguments("sources")]
    public async Task Run_When_AReadmeOfTheRepositoryThatThePackagePacksChanged_Then_LevelShouldBePatch(string baseKind)
    {
        using var release = new Release(publish: baseKind == "release", packsReadme: true);
        release.Repository.Write("README.md", Readme + "\nMore about orders.\n");

        var result = await release.RunAsync("1.0.1", "--base", baseKind);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain(baseKind == "release" ? "  PA07 patch: The file 'README.md' was changed." : "  PA07 patch: The file 'README.md', which the package packs, changed.")
            .And.NotContain("NO02");
    }

    [Test]
    public async Task Run_When_OnlyCommentsOfTheProjectFileChanged_Then_LevelShouldBeNone()
    {
        using var release = new Release();
        release.Repository.Write("Shop/Shop.csproj", "<!-- The shop. -->\n<Project Sdk=\"Microsoft.NET.Sdk\">\n  <!-- Nothing else. -->\n</Project>\n");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("  NO01 none: Only comments or whitespace of the project file changed. (Shop.dll, net10.0) at Shop/Shop.csproj").And.NotContain("PA09");
    }

    [Test]
    public async Task Run_When_AFileInTheDirectoryOfAShippedProjectChanged_Then_LevelShouldBePatchAsNotAnalyzed()
    {
        using var release = new Release();
        release.Repository.Write("Shop/orders.json", "[]");

        var result = await release.RunAsync("1.0.1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA11 patch: A file in the directory of the project that is neither a C# source nor packed changed, so what it changes is not analyzed. (Shop.dll, net10.0) at Shop/orders.json");
    }

    [Test]
    public async Task Run_When_ProjectsAreGivenAndAPackedProjectWasDeleted_Then_LevelShouldBeMajor()
    {
        using var release = new Release(withTool: true);
        Directory.Delete(release.Repository.GetPath("Shop.Tool"), true);

        var result = await release.RunAsync("1.0.1", "--projects", release.Repository.Path);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("Shop 1.0.1 against 1.0.0: no change that the comparison sees.")
            .And.Contain("Shop.Tool 1.0.0 was packed at v.1.0.0")
            .And.Contain("its project Shop.Tool/Shop.Tool.csproj was deleted")
            .And.Contain("  MA51 major: Shop.Tool was removed from the packages that share their version, so its consumers get no new version of it.")
            .And.NotContain("The bump is predicted");
    }

    [Test]
    public async Task Run_When_ProjectsAreGivenAndAPackedProjectHasNoPackage_Then_ItShouldBeWarnedAbout()
    {
        using var release = new Release();
        release.Repository.Write("Shop.Money/Shop.Money.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var result = await release.RunAsync("1.0.1", "--projects", release.Repository.Path);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine);
        result.Error.Should().Contain("warning SVA1003: The project ").And.Contain("packs Shop.Money, which is not among the packages, so it is not compared.");
    }

    /// <summary>
    /// A repository with a project, whose release is tagged v.1.0.0 and whose package is in a NuGet source of the repository.
    /// With a tool, a second project is packed as a .NET tool, and with a README, the README of the repository is packed into the package of the project.
    /// </summary>
    private sealed class Release : IDisposable
    {
        private readonly TemporaryDirectory directory = new();

        private readonly bool withTool;
        private readonly bool packsReadme;

        public Release(bool publish = true, bool withTool = false, bool packsReadme = false)
        {
            this.withTool = withTool;
            this.packsReadme = packsReadme;
            this.FeedPath = this.directory.Create("feed");
            this.PackagesPath = this.directory.Create("packages");
            this.GlobalPackagesPath = this.directory.Create("global");
            this.Repository = new TemporaryRepository();
            this.Repository.Write("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            var orderPath = this.Repository.Write(OrderPath, Order);
            var toolProgramPath = withTool ? this.Repository.Write(ToolProgramPath, ToolProgram) : null;
            if (withTool)
            {
                this.Repository.Write("Shop.Tool/Shop.Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            }

            if (packsReadme)
            {
                this.Repository.Write("README.md", Readme);
            }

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
                this.CreateShop("1.0.0", [orderPath]).Write(this.FeedPath, this.Commit);
                if (toolProgramPath != null)
                {
                    CreateTool("1.0.0", toolProgramPath).Write(this.FeedPath, this.Commit);
                }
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

            this.CreateShop(version, sources).Write(this.PackagesPath);
            if (this.withTool && File.Exists(this.Repository.GetPath(ToolProgramPath)))
            {
                File.Delete(Path.Combine(this.PackagesPath, $"Shop.Tool.{version}.nupkg"));
                File.Delete(Path.Combine(this.PackagesPath, $"Shop.Tool.{version}.snupkg"));
                CreateTool(version, this.Repository.GetPath(ToolProgramPath)).Write(this.PackagesPath);
            }

            return ToolRunner.RunAsync(this.GlobalPackagesPath, ["--packages", this.PackagesPath, "--repository", this.RepositoryArgument ?? this.Repository.Path, .. arguments]);
        }

        public void Dispose()
        {
            this.Repository.Dispose();
            this.directory.Dispose();
        }

        private static SamplePackage CreateTool(string version, string programPath)
        {
            return new SamplePackage("Shop.Tool", version)
                .WithSources("net10.0", [programPath], isTool: true)
                .WithFile("tools/net10.0/any/DotnetToolSettings.xml", ToolSettings)
                .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>");
        }

        private SamplePackage CreateShop(string version, IEnumerable<string> sources)
        {
            var package = new SamplePackage("Shop", version).WithSources("net10.0", sources);
            return this.packsReadme ? package.WithFile("README.md", File.ReadAllText(this.Repository.GetPath("README.md"))).WithMetadata("<readme>README.md</readme>") : package;
        }
    }
}
