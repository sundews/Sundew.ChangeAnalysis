// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeBaseIndexFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Tests analyzing the indexes of the projects of a code base without the compilations they were made from.
/// </summary>
public class CodeBaseIndexFixture
{
    private const string ShopName = "Shop";
    private const string TestsName = "Shop.Tests";
    private const string CalculatorFileName = "Calculator.cs";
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
        using Shop;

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
                new Calculator().Subtract(2, 1);
            }
        }
        """;

    [Test]
    public void Analyze_When_CodeBaseIsTheIndexesOfItsProjects_Then_AnalysisShouldFindTheImpactedEntryPoints()
    {
        var codeBase = CreateCodeBase();
        var codeBaseIndex = CreateIndex(codeBase);
        var testee = new ImpactAnalyzer(new TestEntryPointProvider());

        var result = testee.Analyze(new ChangeSet(codeBase.Modified(ShopName, CalculatorFileName, "return left - right - 1;", "return left - right;")), codeBaseIndex);

        codeBaseIndex.Projects.Select(x => x.AssemblyName).Should().BeEquivalentTo(ShopName, TestsName);
        result.GetAffected().Should().Equal("Shop.Calculator.Subtract(int, int)");
        result.GetImpacted().Should().Equal("CalculatorTests.Subtract");
        result.EntryPoints.Should().AllBeOfType<TestEntryPoint>().And.HaveCount(2);
    }

    [Test]
    public void Analyze_When_NoProviderKnowsTheKindOfTheEntryPoints_Then_TheyShouldBeReportedAsTheIndexStoresThem()
    {
        var codeBase = CreateCodeBase();
        var codeBaseIndex = CreateIndex(codeBase);
        var testee = new ImpactAnalyzer();

        var result = testee.Analyze(new ChangeSet(codeBase.Modified(ShopName, CalculatorFileName, "return left - right - 1;", "return left - right;")), codeBaseIndex);

        result.ImpactedEntryPoints.Select(x => x.EntryPoint).Should().Equal(
            new GenericEntryPoint(new SymbolId(TestsName, "M:CalculatorTests.Subtract"), "CalculatorTests.Subtract", "Test", []));
    }

    private static TestCodeBase CreateCodeBase()
    {
        return new TestCodeBase()
            .AddProject(ShopName, (CalculatorFileName, Calculator))
            .AddProject(TestsName, [ShopName], ("CalculatorTests.cs", CalculatorTests));
    }

    private static CodeBaseIndex CreateIndex(TestCodeBase codeBase)
    {
        return IndexedAnalysis.CreateIndex(IndexedAnalysis.ReferenceAssemblies(codeBase.CodeBase), new TestEntryPointProvider());
    }
}
