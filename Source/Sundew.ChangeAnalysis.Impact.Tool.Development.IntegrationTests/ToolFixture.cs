// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Impact.TUnit;

/// <summary>
/// Tests the tool the way it is used: a solution is built, the tool is given the output directory of the test project, and it lists the impacted tests.
/// </summary>
/// <param name="repository">The repository with the solution, which the tests share. It has been built.</param>
[ClassDataSource<SampleRepository>(Shared = SharedType.PerClass)]
[NotInParallel]
public class ToolFixture(SampleRepository repository)
{
    private const string PriceTest = "Shop.Tests.PriceReportTests.GetPriceLine_Then_ResultShouldContainPriceTimesQuantity";
    private const string TaxTest = "Shop.Tests.PriceReportTests.GetTaxLine_Then_ResultShouldContainAQuarterOfThePrice";
    private const string PriceTestNode = "/Shop.Tests/Shop.Tests/PriceReportTests/GetPriceLine_Then_ResultShouldContainPriceTimesQuantity";
    private const string TaxTestNode = "/Shop.Tests/Shop.Tests/PriceReportTests/GetTaxLine_Then_ResultShouldContainAQuarterOfThePrice";
    private const string AssembliesOption = "--assemblies";
    private const string SinceOption = "--since";
    private const string ResultOption = "--result";
    private const string RepositoryOption = "--repository";
    private const string EntryPointsOption = "--entry-points";
    private const string PluginsOption = "--plugins";
    private const string NoCurrentDirectoryVariable = "NoDefaultCurrentDirectoryInExePath";

    private string OutputDirectory => repository.GetOutputPath(SampleRepository.TestsName, SampleRepository.TargetFramework);

    // The output directory is not part of the repository, so the file is not a change.
    private string ResultFilePath => repository.GetOutputPath(SampleRepository.TestsName, SampleRepository.TargetFramework, "impact.json");

    [Test]
    public async Task RunTool_When_ImplementationChanged_Then_OutputShouldBeTheTestThatReachesItsInterface()
    {
        try
        {
            repository.ChangeDiscountPolicy();
            await repository.BuildAsync();

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, this.ResultFilePath);

            result.ExitCode.Should().Be(0);
            result.OutputLines.Should().Equal(PriceTestNode);
            result.Error.Should().Contain("Impact analysis: 1 of 2 tests of Shop.Tests are impacted by the changes since HEAD.");
            using var document = JsonDocument.Parse(File.ReadAllText(this.ResultFilePath));
            var root = document.RootElement;
            root.GetProperty("assembly").GetString().Should().Be(SampleRepository.TestsName);
            root.GetProperty("since").GetString().Should().Be("HEAD");
            root.GetProperty("entryPoints").GetInt32().Should().Be(2);
            root.GetProperty("impactedEntryPoints").EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Equal(PriceTest);
            root.GetProperty("impactedEntryPoints")[0].GetProperty("kind").GetString().Should().Be(TUnitEntryPointProvider.TUnitKind);
            root.GetProperty("impactedEntryPoints")[0].GetProperty("path").EnumerateArray().Select(x => x.GetProperty("cause").GetString()).Should().Equal(
                "Reference",
                "Reference",
                "Reference",
                "Implementation",
                "Changed");
            root.GetProperty("impactedEntryPoints")[0].GetProperty("filter").GetString().Should().Be(PriceTestNode);
            root.GetProperty("filters").EnumerateArray().Select(x => x.GetString()).Should().Equal(PriceTestNode);
            root.GetProperty("affectedSymbols").EnumerateArray().Select(x => x.GetProperty("symbol").GetString()).Should().Equal("Shop.SeasonalDiscountPolicy.Apply(decimal)");
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ChangesWereCommittedSinceTheCommit_Then_OutputShouldBeTheTestsTheyImpact()
    {
        try
        {
            var commit = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
            repository.ChangeTaxRate();
            await repository.GitAsync("commit", "--all", "--message", "Lower the tax");
            await repository.BuildAsync();

            var sinceCommit = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, SinceOption, commit);
            var sinceHead = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            sinceCommit.OutputLines.Should().Equal(TaxTestNode);
            sinceHead.OutputLines.Should().BeEmpty();
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ConstantChanged_Then_OutputShouldBeTheTestThatUsesItsValue()
    {
        try
        {
            repository.ChangeTaxRate();
            await repository.BuildAsync();

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, this.ResultFilePath);

            // No assembly refers to the constant: what uses it is found in the sources.
            result.OutputLines.Should().Equal(TaxTestNode);
            using var document = JsonDocument.Parse(File.ReadAllText(this.ResultFilePath));
            var root = document.RootElement;
            root.GetProperty("impactedEntryPoints")[0].GetProperty("path").EnumerateArray().Select(x => x.GetProperty("symbol").GetString()).Should().Equal(
                TaxTest + "()",
                "Shop.Reporting.PriceReport.GetTaxLine(decimal)",
                "Shop.PriceCalculator.GetTax(decimal)",
                "Shop.Rates.Tax");
            root.GetProperty("affectedSymbols").EnumerateArray().Select(x => x.GetProperty("symbol").GetString()).Should().Equal("Shop.Rates.Tax");
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_BuildServerWroteOtherPathsForTheSourceFiles_Then_OutputShouldStillBeTheImpactedTest()
    {
        try
        {
            repository.ChangeDiscountPolicy();
            await repository.RebuildAsync("ContinuousIntegrationBuild=true");

            // What /_/ stands for is the repository the tool runs in.
            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            result.OutputLines.Should().Equal(PriceTestNode);
            result.Error.Should().NotContain("warning");
        }
        finally
        {
            // The other tests expect the assemblies of a build that wrote the paths as they are.
            await repository.ResetAsync();
            await repository.RebuildAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ProjectFileChanged_Then_TestsThatReachTheProjectShouldBeImpacted()
    {
        try
        {
            repository.Write("Shop/Shop.csproj", repository.Read("Shop/Shop.csproj").Replace("</Project>", "  <!-- changed -->\n</Project>", StringComparison.Ordinal));
            await repository.BuildAsync();

            // The project file of a project is the one above its source files.
            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            result.OutputLines.Should().BeEquivalentTo(PriceTestNode, TaxTestNode);
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ProjectsHaveNoDebugInformation_Then_ToolShouldWarnAndAChangeShouldImpactTheProjectAsAWhole()
    {
        try
        {
            repository.ChangeDiscountPolicy();
            await repository.RebuildAsync("DebugType=none");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            // The dependencies file of the test project says which assemblies are projects, and the project file of one without debug information is the one of the repository that has its name.
            result.Error.Should().Contain("warning SIA1003").And.Contain("Shop has no debug information");
            result.OutputLines.Should().BeEquivalentTo(PriceTestNode, TaxTestNode);
        }
        finally
        {
            // The other tests expect the assemblies of a build with debug information.
            await repository.ResetAsync();
            await repository.RebuildAsync();
        }
    }

    [Test]
    public async Task RunTool_When_NothingChanged_Then_OutputShouldBeEmpty()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

        result.ExitCode.Should().Be(0);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("Impact analysis: 0 of 2 tests of Shop.Tests are impacted by the changes since HEAD.");
    }

    [Test]
    public async Task RunTool_When_FileThatIsNotACSharpSourceChanged_Then_ToolShouldWarnThatWhatItImpactsIsNotKnown()
    {
        try
        {
            repository.Write("README.md", "# Shop\n\nChanged.");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            result.Output.Should().BeEmpty();
            result.Error.Should().Contain("warning SIA1003: 1 changed file is not a C# source, so what it impacts is not known: README.md.");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_SinceIsNotARevision_Then_ToolShouldFailWithTheReason()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, SinceOption, "no-such-revision");

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SIA1001").And.Contain("no-such-revision");
    }

    [Test]
    public async Task RunTool_When_OptionIsNotKnown_Then_ToolShouldFailWithTheUsage()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--project", SampleRepository.TestsName);

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("The option '--project' is not known.").And.Contain("Usage: sia --assemblies <directory>");
    }

    [Test]
    public async Task RunTool_When_PluginsAreChosen_Then_OutputShouldBeWhatTheyFindAndWrite()
    {
        var log = new CreationLogFile();
        try
        {
            var result = await repository.RunToolInAsync(
                repository.Path,
                log.Environment,
                AssembliesOption,
                this.OutputDirectory,
                PluginsOption,
                Path.GetDirectoryName(repository.GetSamplePluginPath())!,
                SinceOption,
                "files#" + SampleRepository.RatesPath,
                EntryPointsOption,
                "names");

            // The plugin is built with copies of the assemblies of the tool, which it is given the tool's instead, so the git and tunit plugins are not there twice.
            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal(TaxTest);
            result.Error.Should().Contain("Impact analysis: 1 of 2 tests of Shop.Tests are impacted by the changes since files#Shop/Rates.cs.");
            log.Read().Should().Equal("NamesEntryPointPlugin", "FilesChangeSourcePlugin");
        }
        finally
        {
            log.Delete();
        }
    }

    [Test]
    public async Task RunTool_When_PluginsAreGivenAndNotChosen_Then_NoneShouldBeCreated()
    {
        var log = new CreationLogFile();
        try
        {
            var result = await repository.RunToolInAsync(repository.Path, log.Environment, AssembliesOption, this.OutputDirectory, PluginsOption, repository.GetSamplePluginPath(), EntryPointsOption, "tunit");

            result.ExitCode.Should().Be(0, result.Error);
            result.Error.Should().Contain("Impact analysis: 0 of 2 tests of Shop.Tests");
            log.Read().Should().BeEmpty();
        }
        finally
        {
            log.Delete();
        }
    }

    [Test]
    public async Task RunTool_When_TwoEntryPointPluginsApply_Then_ToolShouldFailAndAskForOne()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, PluginsOption, repository.GetSamplePluginPath());

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SIA1001: More than one entry point plugin applies").And.Contain("tunit, names").And.Contain("Choose one with --entry-points.");
    }

    [Test]
    public async Task RunTool_When_APluginIsAmongTheAssemblies_Then_ItShouldNotBeLoaded()
    {
        var pluginPath = repository.GetSamplePluginPath();
        var copyPath = Path.Combine(this.OutputDirectory, Path.GetFileName(pluginPath));
        var log = new CreationLogFile();
        try
        {
            File.Copy(pluginPath, copyPath, true);

            var result = await repository.RunToolInAsync(repository.Path, log.Environment, AssembliesOption, this.OutputDirectory);

            // Only the plugins that --plugins names are read, so the TUnit plugin is the only one that applies.
            result.ExitCode.Should().Be(0, result.Error);
            result.Error.Should().Contain("Impact analysis: 0 of 2 tests of Shop.Tests");
            log.Read().Should().BeEmpty();
        }
        finally
        {
            File.Delete(copyPath);
            log.Delete();
        }
    }

    [Test]
    public async Task RunTool_When_ChangeSourceIsNotKnown_Then_ToolShouldFailWithTheChangeSourcesThereAre()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, SinceOption, "svn#1234");

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("error SIA1001: No change source is called 'svn'. The change sources are: git.");
    }

    [Test]
    public async Task RunTool_When_PluginPathDoesNotExist_Then_ToolShouldFail()
    {
        var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, PluginsOption, "no-such-plugin.dll");

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("error SIA1001: The plugin path 'no-such-plugin.dll' does not exist.");
    }

    [Test]
    public async Task RunTool_When_ResultFileIsInTheRepository_Then_ItShouldNotBeAChange()
    {
        try
        {
            var resultFilePath = repository.GetPath("impact.json");
            await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, resultFilePath);

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, SinceOption, "git#HEAD", ResultOption, resultFilePath);

            File.Exists(resultFilePath).Should().BeTrue();
            result.ExitCode.Should().Be(0, result.Error);
            result.Error.Should().Contain("are impacted by the changes since git#HEAD.").And.NotContain("warning");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_CurrentDirectoryHasAGitExecutable_Then_ItShouldNotBeRun()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Impact.Tool", Guid.NewGuid().ToString("N"));
        try
        {
            // An executable called git that fails. Windows starts a program from the current directory unless the environment says not to.
            Directory.CreateDirectory(directory);
            if (OperatingSystem.IsWindows())
            {
                File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(directory, "git.exe"));
            }
            else
            {
                var path = Path.Combine(directory, "git");
                await File.WriteAllTextAsync(path, "#!/bin/sh\nexit 1\n");
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var result = await repository.RunToolInAsync(
                directory,
                new Dictionary<string, string?> { [NoCurrentDirectoryVariable] = null },
                AssembliesOption,
                this.OutputDirectory,
                RepositoryOption,
                repository.Path);

            result.ExitCode.Should().Be(0, result.Error);
            result.Error.Should().Contain("Impact analysis: 0 of 2 tests of Shop.Tests");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private async Task ResetAsync()
    {
        // The other tests expect the assemblies of what was committed first.
        await repository.ResetAsync();
        await repository.BuildAsync();
    }
}
