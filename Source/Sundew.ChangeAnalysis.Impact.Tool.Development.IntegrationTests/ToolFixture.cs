// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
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
            var inNamespace = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.SeasonalDiscountPolicy");
            var inOtherNamespace = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.NoDiscountPolicy");

            // The dependencies file of the test project says which assemblies are projects, and the project file of one without debug information is the one of the repository that has its name.
            result.Error.Should().Contain("warning SIA1003").And.Contain("Shop has no debug information");
            result.OutputLines.Should().BeEquivalentTo(PriceTestNode, TaxTestNode);

            // What changed is read from the texts of the file, since the assembly does not say what the file declares.
            inNamespace.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            inNamespace.Error.Should().Contain("because Shop.SeasonalDiscountPolicy.Apply changed, which the namespace rule 'Shop.SeasonalDiscountPolicy' given with --impact-all matches.");
            inOtherNamespace.OutputLines.Should().BeEquivalentTo(PriceTestNode, TaxTestNode);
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
    public async Task RunTool_When_AChangedFileMatchesAPathRuleOfTheConfiguration_Then_EveryTestShouldBeImpacted()
    {
        try
        {
            repository.Write(".sia.json", """{ "impactAll": { "paths": [ "README.md", "eng/**" ] } }""");
            repository.Write("README.md", "# Shop\n\nChanged.");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, this.ResultFilePath);

            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            result.Error.Should().Contain("Impact analysis: all 2 tests of Shop.Tests are impacted by the changes since HEAD, because README.md matches the path rule 'README.md' of .sia.json.");
            using var document = JsonDocument.Parse(File.ReadAllText(this.ResultFilePath));
            var everything = document.RootElement.GetProperty("everything");
            everything.GetProperty("rule").GetString().Should().Be("path:README.md");
            everything.GetProperty("origin").GetString().Should().Be(".sia.json");
            everything.GetProperty("subject").GetString().Should().Be("README.md");
            document.RootElement.GetProperty("filters").EnumerateArray().Select(x => x.GetString()).Should().Equal("/Shop.Tests/*/*/*");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    [Arguments("path:eng/**", "eng/build/Versions.props", true)]
    [Arguments("path:eng/*.props", "eng/build/Versions.props", false)]
    [Arguments("path:.config/dotnet-tools.json", ".config/dotnet-tools.json", true)]
    [Arguments("path:./.github/**", ".github/workflows/ci.yml", true)]
    [Arguments("path:.editorconfig", "editorconfig", false)]
    [Arguments("project:Shop", "Shop/notes.txt", true)]
    [Arguments("project:Shop.csproj", "Shop/notes.txt", true)]
    [Arguments("project:Shop/Shop.csproj", "Shop/notes.txt", true)]
    [Arguments("project:/Shop/Shop.csproj", "Shop/notes.txt", true)]
    [Arguments("project:Shop.Reporting", "Shop/notes.txt", false)]
    [Arguments("project:Shop.R*", "Shop.Reporting/notes.txt", true)]
    [Arguments("project:*.Reporting", "Shop/notes.txt", false)]
    [Arguments("project:Sh?p", "Shop/notes.txt", true)]
    [Arguments("project:Shop.R*.csproj", "Shop.Reporting/notes.txt", true)]
    [Arguments("project:*/Shop.csproj", "Shop/notes.txt", true)]
    [Arguments("project:**/*.Reporting.csproj", "Shop/notes.txt", false)]
    [Arguments("project:Tool*", "Tools/Tools.csproj|Tools/notes.txt", true)]
    [Arguments("project:Shop**/*.csproj", "Shop.Reporting/notes.txt", true)]
    [Arguments("project:Shop**/*.csproj", "Shopping.csproj", false)]
    [Arguments("path:eng/Tool**/*.props", "eng/Tools.props", false)]
    [Arguments("path:eng/Tool**/*.props", "eng/Tools/Versions.props", true)]
    [Arguments("project:Shop", "Shop/Plugins/Plugins.csproj", false)]
    [Arguments("project:Shop", "Shop/Plugins/Plugins.csproj|Shop/Plugins/notes.txt", false)]
    [Arguments("unanalyzed", "Shop/notes.txt", true)]
    public async Task RunTool_When_ARuleIsGivenOnTheCommandLine_Then_EveryTestShouldBeImpactedWhenAChangeMatchesIt(string rule, string changedPaths, bool isEverything)
    {
        try
        {
            foreach (var changedPath in changedPaths.Split('|'))
            {
                repository.Write(changedPath, "Changed");
            }

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", rule);

            result.ExitCode.Should().Be(0, result.Error);
            if (isEverything)
            {
                result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
                result.Error.Should().Contain("Impact analysis: all 2 tests of Shop.Tests are impacted").And.Contain("given with --impact-all");
            }
            else
            {
                result.Output.Should().BeEmpty();
            }
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ANestedRepositoryHasACopyOfAProject_Then_TheProjectOfTheRepositoryShouldMatch()
    {
        var nested = repository.GetPath("Nested");
        try
        {
            // A worktree or a clone inside the repository, such as one that a tool works in, has copies of its projects.
            repository.Write("Tools/Tools.csproj", "<Project />");
            repository.Write("Tools/notes.txt", "Notes");
            await repository.GitAsync("init", "--quiet", "Nested");
            repository.Write("Nested/Tools/Tools.csproj", "<Project />");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Tools");

            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            result.Error.Should().Contain("because Tools/").And.Contain("is a change of the project 'Tools'");
        }
        finally
        {
            // Git does not clean a nested repository.
            if (Directory.Exists(nested))
            {
                foreach (var file in Directory.EnumerateFiles(nested, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(nested, true);
            }

            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_AProjectRuleHasAWildcard_Then_TheProjectThatMatchedShouldBeNamed()
    {
        try
        {
            repository.Write("Shop.Reporting/notes.txt", "Changed");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, this.ResultFilePath, "--impact-all", "project:*.Reporting");

            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            result.Error.Should().Contain("because Shop.Reporting/notes.txt is a change of the project 'Shop.Reporting', which the project rule '*.Reporting' given with --impact-all matches.");
            using var document = JsonDocument.Parse(File.ReadAllText(this.ResultFilePath));
            var everything = document.RootElement.GetProperty("everything");
            everything.GetProperty("rule").GetString().Should().Be("project:*.Reporting");
            everything.GetProperty("project").GetString().Should().Be("Shop.Reporting");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_ADeclarationInANamespaceOfARuleChanged_Then_EveryTestShouldBeImpacted()
    {
        try
        {
            repository.ChangeDiscountPolicy();
            await repository.BuildAsync();

            var inNamespace = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop");
            var withWildcard = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.Seasonal*");
            var withWildcardAbove = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:*hop");
            var inOtherNamespace = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.Reporting");

            inNamespace.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            inNamespace.Error.Should().Contain("because Shop.SeasonalDiscountPolicy.Apply changed, which the namespace rule 'Shop' given with --impact-all matches.");
            withWildcard.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            withWildcardAbove.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            inOtherNamespace.OutputLines.Should().Equal(PriceTestNode);
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_AMemberThatImplementsOneOfAnotherProjectIsRemoved_Then_OnlyRulesOfItsOwnProjectShouldMatch()
    {
        try
        {
            const string ReportDiscountPolicyPath = "Shop.Reporting/ReportDiscountPolicy.cs";
            const string ReportDiscountPolicy = """
                namespace Shop.Reporting;

                public sealed class ReportDiscountPolicy : Shop.IDiscountPolicy
                {
                    public decimal Apply(decimal price)
                    {
                        return price;
                    }
                }
                """;
            repository.Write(ReportDiscountPolicyPath, ReportDiscountPolicy);
            await repository.GitAsync("add", "--all");
            await repository.GitAsync("commit", "--message", "Report discount policy");
            await repository.BuildAsync();
            repository.Write(ReportDiscountPolicyPath, ReportDiscountPolicy[..ReportDiscountPolicy.IndexOf("    public", StringComparison.Ordinal)] + "}\n");

            var ofInterfaceProject = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, ResultOption, this.ResultFilePath, "--impact-all", "project:Shop");
            var ofInterface = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.IDiscountPolicy");
            var ofOwnProject = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Shop.Reporting");

            // The removal affects the member of the interface, which did not change itself.
            ofInterfaceProject.ExitCode.Should().Be(0, ofInterfaceProject.Error);
            using var document = JsonDocument.Parse(File.ReadAllText(this.ResultFilePath));
            document.RootElement.GetProperty("affectedSymbols").EnumerateArray().Select(x => x.GetProperty("symbol").GetString()).Should().Contain(x => x!.StartsWith("Shop.IDiscountPolicy.Apply", StringComparison.Ordinal));
            ofInterfaceProject.OutputLines.Should().NotContain("/Shop.Tests/*/*/*");
            ofInterface.OutputLines.Should().NotContain("/Shop.Tests/*/*/*");
            ofOwnProject.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            ofOwnProject.Error.Should().Contain("because Shop.Reporting/ReportDiscountPolicy.cs is a change of the project 'Shop.Reporting'");

            // When the member of the interface changes too, that is its change, though the removal reached it first.
            repository.Write("Shop/IDiscountPolicy.cs", repository.Read("Shop/IDiscountPolicy.cs").Replace("decimal price", "decimal amount", StringComparison.Ordinal));
            var ofChangedInterfaceProject = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Shop");
            var ofChangedInterface = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "namespace:Shop.IDiscountPolicy");

            ofChangedInterfaceProject.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            ofChangedInterfaceProject.Error.Should().Contain("because Shop/IDiscountPolicy.cs is a change of the project 'Shop'");
            ofChangedInterface.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            ofChangedInterface.Error.Should().Contain("because Shop.IDiscountPolicy.Apply changed");
        }
        finally
        {
            await this.ResetAsync();
        }
    }

    [Test]
    [Arguments("utf-8")]
    [Arguments("utf-16")]
    public async Task RunTool_When_TheConfigurationHasAByteOrderMark_Then_ItsRulesShouldBeRead(string encodingName)
    {
        try
        {
            // An editor writes a byte order mark of UTF-8, and Windows PowerShell 5.1 writes UTF-16 with one.
            File.WriteAllText(repository.GetPath(".sia.json"), """{ "impactAll": { "paths": [ "README.md" ] } }""", Encoding.GetEncoding(encodingName));
            repository.Write("README.md", "# Shop\n\nChanged.");

            var result = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);

            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    [Arguments("")]
    [Arguments("Shop")]
    public async Task RunTool_When_TheRepositoryIsGivenThroughALink_Then_PathRulesShouldMatch(string linkedDirectory)
    {
        var link = Path.Combine(Path.GetTempPath(), "sia-link-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // A junction needs no privilege, unlike a symbolic link.
                using var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, repository.GetPath(linkedDirectory)]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
                await process.WaitForExitAsync();
                process.ExitCode.Should().Be(0);
            }
            else
            {
                Directory.CreateSymbolicLink(link, repository.GetPath(linkedDirectory));
            }

            // A link to a directory inside the repository has the repository above what it leads to, where the rules of .sia.json are read from too.
            repository.Write(".sia.json", """{ "impactAll": { "paths": [ "eng/**" ] } }""");
            repository.Write("README.md", "# Shop\n\nChanged.");

            var result = await repository.RunToolInAsync(link, new Dictionary<string, string?>(), AssembliesOption, this.OutputDirectory, RepositoryOption, link, "--impact-all", "path:README.md");

            result.ExitCode.Should().Be(0, result.Error);
            result.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            result.Error.Should().Contain("because README.md matches the path rule 'README.md'");
        }
        finally
        {
            // Only the link is deleted, not what it links to.
            if (Directory.Exists(link))
            {
                Directory.Delete(link, false);
            }

            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_TheChangeSourceHasNoRoot_Then_RulesShouldBeReadFromTheRepositoryAndRelativeToIt()
    {
        try
        {
            repository.Write(".sia.json", """{ "impactAll": { "paths": [ "Shop/*.cs" ] } }""");
            var fromConfiguration = await repository.RunToolInAsync(
                repository.Path,
                new Dictionary<string, string?>(),
                AssembliesOption,
                this.OutputDirectory,
                PluginsOption,
                Path.GetDirectoryName(repository.GetSamplePluginPath())!,
                SinceOption,
                "files#" + SampleRepository.RatesPath,
                EntryPointsOption,
                "names");

            fromConfiguration.ExitCode.Should().Be(0, fromConfiguration.Error);
            fromConfiguration.OutputLines.Should().BeEquivalentTo(PriceTest, TaxTest);
            fromConfiguration.Error.Should().Contain("matches the path rule 'Shop/*.cs' of .sia.json");
        }
        finally
        {
            await repository.ResetAsync();
        }

        var result = await repository.RunToolInAsync(
            repository.Path,
            new Dictionary<string, string?>(),
            AssembliesOption,
            this.OutputDirectory,
            PluginsOption,
            Path.GetDirectoryName(repository.GetSamplePluginPath())!,
            SinceOption,
            "files#" + SampleRepository.RatesPath,
            EntryPointsOption,
            "names",
            "--impact-all",
            "path:" + SampleRepository.RatesPath);

        // The plugin gives no filter that selects every test, so the filter of each is written.
        result.ExitCode.Should().Be(0, result.Error);
        result.OutputLines.Should().BeEquivalentTo(PriceTest, TaxTest);
        result.Error.Should().Contain("Impact analysis: all 2 tests of Shop.Tests are impacted");
    }

    [Test]
    public async Task RunTool_When_AProjectIsNotOneOfTheTests_Then_ItsRuleShouldMatchTheChangesOfItsOwnFiles()
    {
        try
        {
            repository.Write("Root.csproj", "<Project />");
            repository.Write("notes.txt", "Notes");
            repository.Write("Tools/Tools.csproj", "<Project />");
            repository.Write("Tools/notes.txt", "Notes");
            await repository.GitAsync("add", "--all");
            await repository.GitAsync("commit", "--message", "Projects that are no part of the tests");

            // The project file of another project in the same directory is no file of the project.
            repository.Write("Shop/Shop.Legacy.csproj", "<Project />");
            var ofProjectFileBeside = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Shop");

            // A project at the root of the repository has the files that no other project has.
            repository.Write("Shop/notes.txt", "Changed");
            var ofOtherProject = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Root");
            repository.Write("notes.txt", "Changed");
            var ofRoot = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Root");
            await repository.GitAsync("reset", "--hard", "HEAD");
            await repository.GitAsync("clean", "--force", "-d");

            // A deleted project is found by its project file among the changes.
            Directory.Delete(repository.GetPath("Tools"), true);
            var ofDeleted = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--impact-all", "project:Tools");

            ofOtherProject.ExitCode.Should().Be(0, ofOtherProject.Error);
            ofOtherProject.Output.Should().BeEmpty();
            ofProjectFileBeside.ExitCode.Should().Be(0, ofProjectFileBeside.Error);
            ofProjectFileBeside.Output.Should().BeEmpty();
            ofRoot.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            ofRoot.Error.Should().Contain("because notes.txt is a change of the project 'Root'");
            ofDeleted.OutputLines.Should().Equal("/Shop.Tests/*/*/*");
            ofDeleted.Error.Should().Contain("is a change of the project 'Tools'");
        }
        finally
        {
            await repository.ResetAsync();
        }
    }

    [Test]
    public async Task RunTool_When_TheConfigurationIsNotValid_Then_ToolShouldFailUnlessItIsNotRead()
    {
        try
        {
            repository.Write(".sia.json", """{ "impactAll": { "path": [ "README.md" ] } }""");

            var withConfiguration = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory);
            var withoutConfiguration = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--no-config");
            var withUnknownRule = await repository.RunToolAsync(AssembliesOption, this.OutputDirectory, "--no-config", "--impact-all", "folder:eng");

            withConfiguration.ExitCode.Should().Be(1);
            withConfiguration.Error.Should().Contain("error SIA1001").And.Contain("'impactAll.path' of").And.Contain("is not known: the rules are paths, projects, namespaces and unanalyzed.");
            withoutConfiguration.ExitCode.Should().Be(0, withoutConfiguration.Error);
            withoutConfiguration.Output.Should().BeEmpty();
            withUnknownRule.ExitCode.Should().Be(1);
            withUnknownRule.Error.Should().Contain("The rule 'folder:eng' of --impact-all is not known");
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
