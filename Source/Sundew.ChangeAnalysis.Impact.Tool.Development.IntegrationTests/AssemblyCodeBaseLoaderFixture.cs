// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyCodeBaseLoaderFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.TUnit;

/// <summary>
/// Tests loading a code base from the output directory of a test project that a build wrote, which is what the tool analyzes.
/// </summary>
/// <param name="repository">The repository with the solution, which the tests share. It has been built.</param>
[ClassDataSource<SampleRepository>(Shared = SharedType.PerClass)]
[NotInParallel]
public class AssemblyCodeBaseLoaderFixture(SampleRepository repository)
{
    private const string PriceTest = "Shop.Tests.PriceReportTests.GetPriceLine_Then_ResultShouldContainPriceTimesQuantity";

    // The dependencies file of an application that only depends on the library, as a test project that references the application gets it.
    private const string ApplicationDependencies = """
        {
          "runtimeTarget": { "name": ".NETCoreApp,Version=v11.0" },
          "targets": { ".NETCoreApp,Version=v11.0": { "{0}/1.0.0": { "runtime": { "{0}.dll": {} } } } },
          "libraries": { "{0}/1.0.0": { "type": "project", "serviceable": false, "sha512": "" } }
        }
        """;

    private static readonly IAssemblyEntryPointProvider[] EntryPointProviders = [new TUnitAssemblyEntryPointProvider()];

    private string OutputDirectory => repository.GetOutputPath(SampleRepository.TestsName, SampleRepository.TargetFramework);

    [Test]
    public async Task LoadAsync_When_DirectoryIsTheOutputDirectoryOfTheTestProject_Then_ProjectsShouldBeTheAssembliesThatWereCompiledFromSourcesThatExist()
    {
        var result = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Diagnostics.Should().BeEmpty();
        result.Value.RootAssemblyName.Should().Be(SampleRepository.TestsName);
        var projects = result.Value.CodeBaseIndex.Projects;
        projects.Select(x => x.AssemblyName).Should().BeEquivalentTo(SampleRepository.LibraryName, SampleRepository.ReportingName, SampleRepository.TestsName);
        projects.Select(x => x.ProjectFilePath).Should().BeEquivalentTo(
            repository.GetPath("Shop/Shop.csproj"),
            repository.GetPath("Shop.Reporting/Shop.Reporting.csproj"),
            repository.GetPath("Shop.Tests/Shop.Tests.csproj"));
        var testsIndex = projects.Single(x => x.AssemblyName == SampleRepository.TestsName);

        // The tests only use the reporting library. The dependencies file of the test project says that it references the other library as well.
        testsIndex.ReferencedAssemblies.Should().Equal(SampleRepository.LibraryName, SampleRepository.ReportingName);
        testsIndex.PreprocessorSymbols.Should().Contain("NET11_0");
        testsIndex.Files.Select(x => x.Path).Should().Contain(repository.GetPath("Shop.Tests/PriceReportTests.cs"));
        testsIndex.EntryPoints.Select(x => x.Kind).Should().Equal(TUnitEntryPointProvider.TUnitKind, TUnitEntryPointProvider.TUnitKind);
    }

    [Test]
    public async Task LoadAsync_When_DirectoryHasTheDependenciesFileOfAnApplicationTheTestProjectReferences_Then_TestProjectShouldStillBeTheProjectThatWasBuilt()
    {
        var dependenciesFilePath = Path.Combine(this.OutputDirectory, SampleRepository.LibraryName + ".deps.json");
        try
        {
            File.WriteAllText(dependenciesFilePath, ApplicationDependencies.Replace("{0}", SampleRepository.LibraryName, StringComparison.Ordinal));

            var result = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders);

            // The dependencies file of the test project names the application, and the one of the application does not name the test project.
            result.IsSuccess.Should().BeTrue();
            result.Value!.RootAssemblyName.Should().Be(SampleRepository.TestsName);
            result.Value.CodeBaseIndex.Projects.Single(x => x.AssemblyName == SampleRepository.TestsName).ReferencedAssemblies.Should().Equal(SampleRepository.LibraryName, SampleRepository.ReportingName);
        }
        finally
        {
            File.Delete(dependenciesFilePath);
        }
    }

    [Test]
    public async Task LoadAsync_When_NoDependenciesFileNamesAllTheOthers_Then_ProjectThatWasBuiltShouldNotBeKnown()
    {
        var dependenciesFilePath = Path.Combine(this.OutputDirectory, "Other.deps.json");
        try
        {
            File.WriteAllText(dependenciesFilePath, ApplicationDependencies.Replace("{0}", "Other", StringComparison.Ordinal));

            var result = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders);

            // The projects are still those compiled from source files that exist, and the references are those that the assemblies use.
            result.IsSuccess.Should().BeTrue();
            result.Value!.RootAssemblyName.Should().BeNull();
            result.Value.CodeBaseIndex.Projects.Select(x => x.AssemblyName).Should().BeEquivalentTo(SampleRepository.LibraryName, SampleRepository.ReportingName, SampleRepository.TestsName);
            result.Value.CodeBaseIndex.Projects.Single(x => x.AssemblyName == SampleRepository.TestsName).ReferencedAssemblies.Should().Equal(SampleRepository.ReportingName);
        }
        finally
        {
            File.Delete(dependenciesFilePath);
        }
    }

    [Test]
    public async Task LoadAsync_When_ProjectsAreGiven_Then_ProjectThatWasBuiltShouldReferenceAllOfThem()
    {
        var options = new AssemblyLoadOptions
        {
            Projects =
            [
                new AssemblyProject(SampleRepository.TestsName, repository.GetPath("Shop.Tests/Shop.Tests.csproj")),
                new AssemblyProject(SampleRepository.ReportingName, repository.GetPath("Shop.Reporting/Shop.Reporting.csproj")),
                new AssemblyProject(SampleRepository.LibraryName, repository.GetPath("Shop/Shop.csproj")),
            ],
            RootAssemblyName = SampleRepository.TestsName,
        };

        var result = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders, options);

        // The tests only use the reporting library, which is all their assembly refers to.
        result.IsSuccess.Should().BeTrue();
        result.Value!.Diagnostics.Should().BeEmpty();
        var projects = result.Value.CodeBaseIndex.Projects;
        projects.Select(x => x.AssemblyName).Should().Equal(SampleRepository.TestsName, SampleRepository.ReportingName, SampleRepository.LibraryName);
        projects[0].ReferencedAssemblies.Should().Equal(SampleRepository.LibraryName, SampleRepository.ReportingName);
        projects[1].ReferencedAssemblies.Should().Equal(SampleRepository.LibraryName);
    }

    [Test]
    public async Task LoadAsync_When_AssemblyOfAProjectIsNotInTheDirectory_Then_DiagnosticsShouldSayWhatThatMeans()
    {
        var options = new AssemblyLoadOptions { Projects = [new AssemblyProject(SampleRepository.TestsName), new AssemblyProject("Shop.Missing", repository.GetPath("Shop.Missing/Shop.Missing.csproj"))] };

        var result = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders, options);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CodeBaseIndex.Projects.Select(x => x.AssemblyName).Should().Equal(SampleRepository.TestsName, "Shop.Missing");
        result.Value.Diagnostics.Should().ContainSingle().Which.Should().Contain("Shop.Missing").And.Contain("impacts the project as a whole");
    }

    [Test]
    public async Task LoadAsync_When_DirectoryDoesNotExist_Then_ResultShouldBeDirectoryNotFound()
    {
        var result = await AssemblyCodeBaseLoader.LoadAsync(repository.GetPath("no-such-directory"), EntryPointProviders);

        result.Error.Should().BeOfType<AssemblyLoadError.DirectoryNotFound>();
    }

    [Test]
    public async Task LoadAsync_When_BuildWroteOtherPathsForTheSourceFiles_Then_SourceRootShouldSayWhereTheyAre()
    {
        try
        {
            await repository.RebuildAsync("ContinuousIntegrationBuild=true");

            var withoutSourceRoots = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders);
            var withSourceRoot = await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders, new AssemblyLoadOptions { SourceRoots = [SourceRoot.ForRepository(repository.Path)] });

            // The build of a build server writes the directory of the repository as /_/. The dependencies file of the test project still says which assemblies are projects,
            // and the loader says why their files are not known.
            withoutSourceRoots.IsSuccess.Should().BeTrue();
            withoutSourceRoots.Value!.Diagnostics.Should().HaveCount(3).And.AllSatisfy(x => x.Should().Contain("names no source file that exists"));
            withSourceRoot.IsSuccess.Should().BeTrue();
            withSourceRoot.Value!.Diagnostics.Should().BeEmpty();
            withSourceRoot.Value.CodeBaseIndex.Projects.Single(x => x.AssemblyName == SampleRepository.LibraryName).Files.Select(x => x.Path).Should().Contain(repository.GetPath(SampleRepository.DiscountPolicyPath));
        }
        finally
        {
            // The other tests expect the assemblies of a build that wrote the paths as they are.
            await repository.RebuildAsync();
        }
    }

    [Test]
    public async Task AnalyzeAsync_When_ImplementationChangedAndSolutionWasBuilt_Then_TestThatReachesItsInterfaceShouldBeImpacted()
    {
        try
        {
            repository.ChangeDiscountPolicy();
            await repository.BuildAsync();
            var codeBaseIndex = (await AssemblyCodeBaseLoader.LoadAsync(this.OutputDirectory, EntryPointProviders)).Value!.CodeBaseIndex;
            var testee = new ImpactAnalyzer(new TUnitEntryPointProvider());

            var result = await testee.AnalyzeAsync(new GitChangeSource(repository.Path), codeBaseIndex);

            result.IsSuccess.Should().BeTrue();
            result.Value!.AffectedSymbols.Select(x => x.Symbol.Name).Should().Equal("Shop.SeasonalDiscountPolicy.Apply(decimal)");
            result.Value.EntryPoints.Should().HaveCount(2);
            result.Value.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal(PriceTest);
            result.Value.ImpactedEntryPoints[0].EntryPoint.Should().BeOfType<TUnitTest>();
            result.Value.ImpactedEntryPoints[0].Path.Select(x => x.Symbol.Name).Should().Equal(
                PriceTest + "()",
                "Shop.Reporting.PriceReport.GetPriceLine(decimal, int)",
                "Shop.PriceCalculator.GetPrice(decimal, int)",
                "Shop.IDiscountPolicy.Apply(decimal)",
                "Shop.SeasonalDiscountPolicy.Apply(decimal)");
            result.Value.UnanalyzedChanges.Should().BeEmpty();
        }
        finally
        {
            await repository.ResetAsync();
            await repository.BuildAsync();
        }
    }
}
