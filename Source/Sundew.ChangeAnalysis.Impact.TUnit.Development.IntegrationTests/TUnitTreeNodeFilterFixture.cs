// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitTreeNodeFilterFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests;

using AwesomeAssertions;

/// <summary>
/// Tests the filters that select tests when a TUnit test application is run.
/// </summary>
public class TUnitTreeNodeFilterFixture
{
    [Test]
    public void Create_Then_ThereShouldBeAFilterForEachTestClass()
    {
        var tests = new[]
        {
            CreateTest("Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Places"),
            CreateTest("Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Cancels"),
            CreateTest("Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Places"),
            CreateTest("Shop.Tests", "Shop.Tests", "CalculatorTests", "Adds"),
            CreateTest("Core.Tests", string.Empty, "ClockTests", "Ticks"),
        };

        var result = TUnitTreeNodeFilter.Create(tests);

        result.Should().Equal(
            new TUnitTreeNodeFilter("Core.Tests", "/Core.Tests/*/ClockTests/Ticks"),
            new TUnitTreeNodeFilter("Shop.Tests", "/Shop.Tests/Shop.Tests/CalculatorTests/Adds"),
            new TUnitTreeNodeFilter("Shop.Tests", "/Shop.Tests/Shop.Tests.Orders/OrderTests/(Cancels|Places)"));
    }

    [Test]
    public void TreeNodeFilter_Then_ResultShouldSelectTheTest()
    {
        var testee = CreateTest("Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Places");

        var result = testee.TreeNodeFilter;

        result.Should().Be("/Shop.Tests/Shop.Tests.Orders/OrderTests/Places");
    }

    private static TUnitTest CreateTest(string assemblyName, string @namespace, string className, string methodName)
    {
        return new TUnitTest(new SymbolId(assemblyName, $"M:{@namespace}.{className}.{methodName}"), $"{@namespace}.{className}.{methodName}", assemblyName, @namespace, className, methodName);
    }

    /// <summary>
    /// A nested test class, whose test is selected by the filter that is created for it when the tests of this project are run with that filter.
    /// </summary>
    public class NestedTests
    {
        [Test]
        public void TreeNodeFilter_When_TestClassIsNested_Then_ResultShouldNameTheClassesItIsNestedIn()
        {
            var testee = CreateTest(
                "Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests",
                "Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests",
                "TUnitTreeNodeFilterFixture+NestedTests",
                nameof(this.TreeNodeFilter_When_TestClassIsNested_Then_ResultShouldNameTheClassesItIsNestedIn));

            var result = testee.TreeNodeFilter;

            result.Should().Be(
                "/Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests/Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests/TUnitTreeNodeFilterFixture+NestedTests/TreeNodeFilter_When_TestClassIsNested_Then_ResultShouldNameTheClassesItIsNestedIn");
        }
    }
}
