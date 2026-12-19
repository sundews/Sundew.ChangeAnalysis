// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolFixture.cs" company="Sundews">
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
using Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// Tests the sva tool on sample packages: the level on the standard output, the findings and the check on the standard error, the result file and the exit code.
/// </summary>
public class ToolFixture
{
    private const string Order = "namespace Shop; public class Order { public void Send() { } public void Cancel() { } }";
    private const string OrderWithoutCancel = "namespace Shop; public class Order { public void Send() { } }";
    private const string Amount = "namespace Money; public class Amount { }";
    private const string OrderWithTotal = "namespace Shop; public class Order { public Money.Amount Total() => new Money.Amount(); }";

    [Test]
    public async Task Run_When_MemberIsRemoved_Then_LevelShouldBeMajorAndFindingShouldBeReported()
    {
        using var directory = new TemporaryDirectory();

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithoutCancel));

        result.ExitCode.Should().Be(0);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("Shop 2.0.0 against 1.0.0: major changes.")
            .And.Contain("  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0)")
            .And.Contain("Versioning: the changes are major and need a major bump, from 1 package compared with the baseline.");
    }

    [Test]
    public async Task Run_When_TheVersionOfThePackageIsTooLowForItsChanges_Then_TheBumpShouldStillBeTheOneThatTheChangesNeed()
    {
        using var directory = new TemporaryDirectory();

        // The versions of the packages play no part: the tool tells the bump, and what sets the version applies it.
        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "1.0.1").WithAssembly("net10.0", OrderWithoutCancel));

        result.ExitCode.Should().Be(0);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().NotContain("error");
    }

    [Test]
    public async Task Run_When_CheckIsGiven_Then_TheOptionShouldNotBeKnown()
    {
        using var directory = new TemporaryDirectory();

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "1.0.1").WithAssembly("net10.0", Order), "--check");

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("The option '--check' is not known.");
    }

    [Test]
    [Arguments(null, "minor")]
    [Arguments("strict", "major")]
    public async Task Run_When_VersionIsBelowOne_Then_MajorChangeShouldNeedAMinorBumpUnlessStrict(string? belowOne, string expectedBump)
    {
        using var directory = new TemporaryDirectory();
        string[] arguments = belowOne == null ? [] : ["--below-one", belowOne];

        var result = await RunAsync(directory, new SamplePackage("Shop", "0.1.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "0.2.0").WithAssembly("net10.0", OrderWithoutCancel), arguments);

        result.ExitCode.Should().Be(0);
        result.Output.Should().Be(expectedBump + Environment.NewLine);
        if (belowOne == null)
        {
            result.Error.Should().Contain("Shop 0.2.0 against 0.1.0: major changes, which need a minor bump below 1.0.");
        }
    }

    [Test]
    public async Task Run_When_ResultIsAsked_Then_FileShouldHaveTheLevelAndTheFindingsOfEachPackage()
    {
        using var directory = new TemporaryDirectory();
        var resultPath = Path.Combine(directory.Path, "result", "versioning.json");

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly(["net10.0", "netstandard2.0"], Order), new SamplePackage("Shop", "2.0.0").WithAssembly(["net10.0", "netstandard2.0"], OrderWithoutCancel), "--result", resultPath);

        result.ExitCode.Should().Be(0);
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        var root = document.RootElement;
        root.GetProperty("level").GetString().Should().Be("major");
        root.GetProperty("bump").GetString().Should().Be("major");
        root.TryGetProperty("check", out _).Should().BeFalse();
        root.GetProperty("versionsBelowOne").GetString().Should().Be("shifted");
        var package = root.GetProperty("packages").EnumerateArray().Single();
        package.GetProperty("id").GetString().Should().Be("Shop");
        package.GetProperty("version").GetString().Should().Be("2.0.0");
        package.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
        package.GetProperty("commit").GetString().Should().Be("0123456789abcdef");
        package.GetProperty("bump").GetString().Should().Be("major");
        package.TryGetProperty("declaredLevel", out _).Should().BeFalse();
        var finding = package.GetProperty("findings").EnumerateArray().Single();
        finding.GetProperty("rule").GetString().Should().Be("MA18");
        finding.GetProperty("level").GetString().Should().Be("major");
        finding.GetProperty("subject").GetString().Should().Be("M:Shop.Order.Cancel");
        finding.GetProperty("assembly").GetString().Should().Be("Shop.dll");
        finding.GetProperty("frameworks").EnumerateArray().Select(x => x.GetString()).Should().Equal("net10.0", "netstandard2.0");
        root.GetProperty("packagesWithoutBaseline").GetArrayLength().Should().Be(0);
        root.GetProperty("baselinePackagesNotFound").GetArrayLength().Should().Be(0);
    }

    [Test]
    public async Task Run_When_FoldersHavePackagesThatDependOnEachOther_Then_EachShouldBeComparedWithItsBaseline()
    {
        using var directory = new TemporaryDirectory();

        // Money 2.0.0 removes a member, so raising it is a major change of Shop, whose API has its types.
        var money1 = new SamplePackage("Money", "1.0.0").WithAssembly("net10.0", "namespace Money; public class Amount { public int Cents => 0; }");
        var money2 = new SamplePackage("Money", "2.0.0").WithAssembly("net10.0", Amount);
        var baseline = directory.Create("baseline");
        var packages = directory.Create("packages");
        money1.Write(baseline);
        new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money1.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "1.0.0").Write(baseline);
        new SamplePackage("Legacy", "1.0.0").WithAssembly("net10.0", Amount).Write(baseline);
        money2.Write(packages);
        new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money2.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "2.0.0").Write(packages);
        new SamplePackage("Extras", "1.0.0").WithAssembly("net10.0", Amount).Write(packages);

        var result = await ToolRunner.RunAsync(directory.Create("global"), "--packages", packages, "--baseline", baseline);

        result.ExitCode.Should().Be(0);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("Money 2.0.0 against 1.0.0: major changes.")
            .And.Contain("Shop 2.0.0 against 1.0.0: major changes.")
            .And.Contain("  MA04 major: The dependency on Money was raised from 1.0.0 to 2.0.0, a new major version whose public API has major changes, and its types are in the public API. (net10.0)")
            .And.Contain("Extras 1.0.0 has no package in the baseline, so it has no level: it is a first release.")
            .And.Contain("Legacy 1.0.0 of the baseline is not among the packages, so it is not compared.")
            .And.Contain("from 2 packages compared with the baseline.")
            .And.NotContain("MI21");
    }

    [Test]
    public async Task Run_When_NoPackageHasABaseline_Then_NoLevelShouldBeWritten()
    {
        using var directory = new TemporaryDirectory();

        var result = await RunAsync(directory, new SamplePackage("Legacy", "1.0.0").WithAssembly("net10.0", Amount), new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order));

        result.ExitCode.Should().Be(0);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("Shop 1.0.0 has no package in the baseline, so it has no level: it is a first release.");
    }

    [Test]
    public async Task Run_When_PackageIsATool_Then_WarningShouldSayWhatIsNotCompared()
    {
        using var directory = new TemporaryDirectory();
        const string ToolPackageType = "<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>";

        var result = await RunAsync(
            directory,
            new SamplePackage("Shop", "1.0.0").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "1"),
            new SamplePackage("Shop", "1.0.1").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "2"));

        result.ExitCode.Should().Be(0);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("  PA07 patch: The file 'tools/net10.0/any/Shop.dll' was changed.")
            .And.Contain("Sundew.ChangeAnalysis.Versioning : warning SVA1003: Shop 1.0.1 has more than its API, which is not compared, so its level is your call for the command line of the tool.");
    }

    [Test]
    [Arguments("", "At least one of the options '--packages' and '--projects' is required.")]
    [Arguments("--since|tag:v.*", "At least one of the options '--packages' and '--projects' is required.")]
    [Arguments("--packages", "The option '--packages' has no value.")]
    [Arguments("--projects", "The option '--projects' has no value.")]
    [Arguments("--projects|a|--baseline|b", "The option '--baseline' cannot be given with '--projects' without '--packages': the projects are compared with the projects at the base of '--since'.")]
    [Arguments("--projects|a|--baseline|b|--base|sources", "The option '--baseline' cannot be given with '--projects' without '--packages': the projects are compared with the projects at the base of '--since'.")]
    [Arguments("--projects|a|--base|loose", "The value 'loose' of '--base' is neither release nor sources.")]
    [Arguments("--packages|a|--source|b", "The option '--source' is not known.")]
    [Arguments("--packages|a|--baseline|b|--below-one|loose", "The value 'loose' of '--below-one' is neither shifted nor strict.")]
    [Arguments("--packages|a|--baseline|b|--below-one|1", "The value '1' of '--below-one' is neither shifted nor strict.")]
    [Arguments("--packages|a|--baseline|b|--max-bump|huge", "The value 'huge' of '--max-bump' is not a bump: none, patch, minor or major.")]
    [Arguments("--packages|a|--baseline|b|--max-bump|1", "The value '1' of '--max-bump' is not a bump: none, patch, minor or major.")]
    [Arguments("--packages|a|--baseline|b|--max-bump|patch,minor", "The value 'patch,minor' of '--max-bump' is not a bump: none, patch, minor or major.")]
    [Arguments("--packages|a|--max-bump", "The option '--max-bump' has no value.")]
    public async Task Run_When_CommandLineIsWrong_Then_ExitCodeShouldBeOneWithTheUsage(string arguments, string expectedError)
    {
        using var directory = new TemporaryDirectory();

        var result = await ToolRunner.RunAsync(directory.Path, arguments.Split('|', StringSplitOptions.RemoveEmptyEntries));

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().StartWith($"Sundew.ChangeAnalysis.Versioning : error SVA1001: {expectedError}").And.Contain("Usage: sva --packages <path> [options]");
    }

    [Test]
    [Arguments("sources")]
    [Arguments("release")]
    [Arguments("Sources")]
    public async Task Run_When_BaseIsGivenWithProjectsWithoutPackages_Then_TheCommandLineShouldBeAccepted(string baseKind)
    {
        using var directory = new TemporaryDirectory();

        // The command line is accepted, and the run fails later, since the folder is no repository.
        var result = await ToolRunner.RunAsync(directory.Path, "--projects", directory.Path, "--repository", directory.Path, "--base", baseKind, "--since", "commit:abc", "--base-version", "1.0.0");

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SVA1001:").And.NotContain("Usage: sva").And.NotContain("cannot be given");
    }

    [Test]
    public async Task Run_When_TheBumpIsAboveTheMaximum_Then_ExitCodeShouldBeTwoWithTheFindingsThatRaisedIt()
    {
        using var directory = new TemporaryDirectory();
        var resultPath = Path.Combine(directory.Path, "result.json");

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithoutCancel), "--max-bump", "minor", "--result", resultPath);

        // The bump, the findings and the result are written as usual before the run fails.
        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().Contain("  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0)")
            .And.Contain("Versioning: the changes are major and need a major bump, from 1 package compared with the baseline.")
            .And.EndWith($"Sundew.ChangeAnalysis.Versioning : error SVA1002: The changes need a major bump, and --max-bump minor allows at most a minor bump: MA18 Shop: The method 'Shop.Order.Cancel()' was removed.{Environment.NewLine}")
            .And.NotContain("SVA1001");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("bump").GetString().Should().Be("major");
        document.RootElement.GetProperty("maxBump").GetString().Should().Be("minor");
        document.RootElement.GetProperty("bumpAllowed").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task Run_When_TheMaximumIsNone_Then_APatchBumpShouldBeAboveIt()
    {
        using var directory = new TemporaryDirectory();
        const string ToolPackageType = "<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>";

        var result = await RunAsync(
            directory,
            new SamplePackage("Shop", "1.0.0").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "1"),
            new SamplePackage("Shop", "1.0.1").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "2"),
            "--max-bump",
            "none");

        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().Contain("error SVA1002: The changes need a patch bump, and --max-bump none allows no bump: PA07 Shop: The file 'tools/net10.0/any/Shop.dll' was changed.");
    }

    [Test]
    [Arguments("1.0.0", "2.0.0", "major", "major")]
    [Arguments("1.0.0", "2.0.0", "Major", "major")]
    [Arguments("0.1.0", "0.2.0", "minor", "minor")]
    [Arguments("0.1.0", "0.2.0", "major", "minor")]
    public async Task Run_When_TheBumpIsAtOrBelowTheMaximum_Then_TheRunShouldSucceed(string baselineVersion, string version, string maxBump, string expectedBump)
    {
        using var directory = new TemporaryDirectory();
        var resultPath = Path.Combine(directory.Path, "result.json");

        // Below 1.0, the major change needs a minor bump, which is what the maximum is compared with.
        var result = await RunAsync(directory, new SamplePackage("Shop", baselineVersion).WithAssembly("net10.0", Order), new SamplePackage("Shop", version).WithAssembly("net10.0", OrderWithoutCancel), "--max-bump", maxBump, "--result", resultPath);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine);
        result.Error.Should().NotContain("error");
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("maxBump").GetString().Should().Be(maxBump.ToLowerInvariant());
        document.RootElement.GetProperty("bumpAllowed").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task Run_When_APatchBumpIsBelowTheMaximum_Then_TheRunShouldSucceed()
    {
        using var directory = new TemporaryDirectory();
        const string ToolPackageType = "<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>";

        var result = await RunAsync(
            directory,
            new SamplePackage("Shop", "1.0.0").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "1"),
            new SamplePackage("Shop", "1.0.1").WithMetadata(ToolPackageType).WithFile("tools/net10.0/any/Shop.dll", "2"),
            "--max-bump",
            "minor");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine);
        result.Error.Should().NotContain("SVA1002");
    }

    [Test]
    public async Task Run_When_VersionIsBelowOneAndStrictWithAMaximum_Then_AMajorChangeShouldBeAboveAMinorMaximum()
    {
        using var directory = new TemporaryDirectory();

        // Strict, the major change of 0.2.0 needs a major bump, and the findings that raised it are the ones whose strict bump is above the maximum.
        var result = await RunAsync(directory, new SamplePackage("Shop", "0.1.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "0.2.0").WithAssembly("net10.0", OrderWithoutCancel), "--below-one", "strict", "--max-bump", "minor");

        result.ExitCode.Should().Be(2, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        result.Error.Should().EndWith($"Sundew.ChangeAnalysis.Versioning : error SVA1002: The changes need a major bump, and --max-bump minor allows at most a minor bump: MA18 Shop: The method 'Shop.Order.Cancel()' was removed.{Environment.NewLine}");
    }

    [Test]
    public async Task Run_When_MoreThanFiveFindingsAreAboveTheMaximum_Then_TheErrorShouldNameFiveAndCountTheRest()
    {
        using var directory = new TemporaryDirectory();
        const string ManyMethods = "namespace Shop; public class Order { public void A() { } public void B() { } public void C() { } public void D() { } public void E() { } public void F() { } public void G() { } }";
        const string NoMethods = "namespace Shop; public class Order { }";

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", ManyMethods), new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", NoMethods), "--max-bump", "patch");

        result.ExitCode.Should().Be(2, result.Error);
        var errorLine = result.Error.Split(Environment.NewLine).Single(x => x.Contains("error SVA1002:"));
        errorLine.Should().StartWith("Sundew.ChangeAnalysis.Versioning : error SVA1002: The changes need a major bump, and --max-bump patch allows at most a patch bump: MA18 Shop: The method 'Shop.Order.")
            .And.EndWith("; and 2 more.");
        errorLine.Split("MA18 Shop: ").Length.Should().Be(6);
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("\"\"")]
    [Arguments("''")]
    public async Task Run_When_TheMaximumIsBlank_Then_ThereShouldBeNoMaximum(string maxBump)
    {
        using var directory = new TemporaryDirectory();
        var resultPath = Path.Combine(directory.Path, "result.json");

        var result = await RunAsync(directory, new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithoutCancel), "--max-bump", maxBump, "--result", resultPath);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine);
        using var document = JsonDocument.Parse(File.ReadAllText(resultPath));
        document.RootElement.GetProperty("maxBump").ValueKind.Should().Be(JsonValueKind.Null);
        document.RootElement.GetProperty("bumpAllowed").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task Run_When_NoPackageHasABaselineWithAMaximum_Then_TheRunShouldSucceed()
    {
        using var directory = new TemporaryDirectory();

        // A first release needs no bump, which any maximum allows.
        var result = await RunAsync(directory, new SamplePackage("Legacy", "1.0.0").WithAssembly("net10.0", Amount), new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order), "--max-bump", "none");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().BeEmpty();
        result.Error.Should().NotContain("SVA1002");
    }

    [Test]
    public async Task Run_When_PackagesDoNotExist_Then_ExitCodeShouldBeOne()
    {
        using var directory = new TemporaryDirectory();
        var missing = Path.Combine(directory.Path, "missing");

        var result = await ToolRunner.RunAsync(directory.Path, "--packages", missing, "--baseline", directory.Path);

        result.ExitCode.Should().Be(1);
        result.Error.Should().Be($"Sundew.ChangeAnalysis.Versioning : error SVA1001: '{missing}' is neither a package file nor a folder.{Environment.NewLine}");
    }

    private static Task<ToolResult> RunAsync(TemporaryDirectory directory, SamplePackage baseline, SamplePackage package, params string[] arguments)
    {
        var baselinePath = baseline.Write(directory.Create("baseline"));
        var packagePath = package.Write(directory.Create("packages"));
        return ToolRunner.RunAsync(directory.Create("global"), ["--packages", packagePath, "--baseline", baselinePath, .. arguments]);
    }
}
