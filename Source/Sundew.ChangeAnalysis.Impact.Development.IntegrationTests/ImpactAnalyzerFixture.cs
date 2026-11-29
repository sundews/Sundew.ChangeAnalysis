// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAnalyzerFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests the analysis as a whole on a small code base: a library and the project that tests it.
/// </summary>
public class ImpactAnalyzerFixture
{
    private const string Calculator = """
        namespace Shop;

        public class Calculator
        {
            public int Add(int left, int right)
            {
                return left + right;
            }

            public int Subtract(int left, int right)
            {
                return left - right;
            }
        }
        """;

    private const string CalculatorTests = """
        namespace Shop.Tests;

        public class CalculatorTests
        {
            [EntryPoint]
            public void Add()
            {
                new Calculator().Add(1, 2);
            }

            [EntryPoint]
            public void Subtract()
            {
                new Calculator().Subtract(1, 2);
            }
        }
        """;

    [Test]
    public void Analyze_When_MethodChanged_Then_OnlyEntryPointsThatReachItShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified("Shop", "Calculator.cs", was: "return right + left;", now: "return left + right;"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind, x.Change)).Should().Equal(("Shop.Calculator.Add(int, int)", CodeSymbolKind.Method, SymbolChangeKind.Modified));
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("CalculatorTests.Add");
        result.EntryPoints.Select(x => x.Name).Should().Equal("CalculatorTests.Add", "CalculatorTests.Subtract");
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_MethodChanged_Then_PathShouldLeadFromEntryPointToChange()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified("Shop", "Calculator.cs", was: "return right + left;", now: "return left + right;"));

        var path = result.ImpactedEntryPoints.Single().Path;
        path.Select(x => x.Symbol.Name).Should().Equal("Shop.Tests.CalculatorTests.Add()", "Shop.Calculator.Add(int, int)");
        path[0].Cause.Should().Be(ImpactCause._Reference);
        path[1].Cause.Should().Be(ImpactCause._Changed(SymbolChangeKind.Modified, TestCodeBase.GetPath("Shop", "Calculator.cs")));
    }

    [Test]
    public void Analyze_When_NothingChanged_Then_NoEntryPointShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze();

        result.AffectedSymbols.Should().BeEmpty();
        result.ImpactedEntryPoints.Should().BeEmpty();
        result.EntryPoints.Should().HaveCount(2);
    }

    [Test]
    public void Analyze_When_EntryPointChanged_Then_ItShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified("Shop.Tests", "CalculatorTests.cs", was: "Subtract(2, 1)", now: "Subtract(1, 2)"));

        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("CalculatorTests.Subtract");
        result.ImpactedEntryPoints.Single().Path.Select(x => x.Symbol.Name).Should().Equal("Shop.Tests.CalculatorTests.Subtract()");
    }

    [Test]
    public void Analyze_When_ChangedFileIsNotPartOfTheCodeBase_Then_ChangeShouldBeUnanalyzed()
    {
        var testee = CreateCodeBase();
        var fileChange = (FileChange)new ModifiedFile(TestCodeBase.GetPath("Shop", "README.md"), "old", "new");

        var result = testee.Analyze(fileChange);

        result.UnanalyzedChanges.Should().Equal(fileChange);
        result.ImpactedEntryPoints.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_ProjectFileChanged_Then_EntryPointsOfProjectsThatReferenceItShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(new ModifiedFile(TestCodeBase.GetProjectFilePath("Shop"), null));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind)).Should().Equal(("Shop", CodeSymbolKind.Assembly));
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("CalculatorTests.Add", "CalculatorTests.Subtract");
        result.ImpactedEntryPoints[0].Path.Select(x => (x.Symbol.Name, x.Cause)).Should().Equal(
            ("Shop.Tests.CalculatorTests.Add()", ImpactCause._Dependency),
            ("Shop.Tests", ImpactCause._Reference),
            ("Shop", ImpactCause._Changed(SymbolChangeKind.Modified, TestCodeBase.GetProjectFilePath("Shop"))));
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    private static TestCodeBase CreateCodeBase()
    {
        return new TestCodeBase()
            .AddProject("Shop", ("Calculator.cs", Calculator))
            .AddProject("Shop.Tests", ["Shop"], ("CalculatorTests.cs", CalculatorTests));
    }
}
