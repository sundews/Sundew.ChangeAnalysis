// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitRunOptionsFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Impact;
using Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// Tests the options that run the impacted TUnit tests in one run, with and without the tests that the test application discovered.
/// </summary>
public class TUnitRunOptionsFixture
{
    private const string Source = """
        namespace Shop.Tests;

        public class OrderTests
        {
            [Test]
            [Arguments(1)]
            [Arguments(2)]
            public void Places(int quantity)
            {
                Log.Write("place");
            }

            [Test]
            public void Cancels()
            {
            }
        }

        public class ShippingTests
        {
            [Test]
            public void Ships()
            {
                Log.Write("ship");
            }
        }

        public static class Log
        {
            public static void Write(string text)
            {
                Console.WriteLine("log" + text);
            }

            public static void Unused()
            {
                Console.WriteLine("unused");
            }
        }

        public class RepositoryTests<T>
        {
            [Test]
            public void Saves()
            {
            }
        }
        """;

    [Test]
    public void GetRunOptions_When_TheImpactedTestsAreInSeveralClasses_Then_OneFilterShouldSelectThemAllAndTellThatItSelectsMore()
    {
        var result = Analyze("\"logged\"", "\"log\"");

        var runOptions = GetRunOptions(new TUnitEntryPointPlugin(), result);

        runOptions.Arguments.Should().Equal("--treenode-filter", "/Shop.Tests/Shop.Tests/(OrderTests|ShippingTests)/(Places|Ships)");
        runOptions.Note.Should().Contain("2 classes");
    }

    [Test]
    public void GetRunOptions_When_TheImpactedTestsAreInOneClass_Then_TheFilterShouldSelectExactlyThem()
    {
        var result = Analyze("\"shipped\"", "\"ship\"");

        var runOptions = GetRunOptions(new TUnitEntryPointPlugin(), result);

        runOptions.Arguments.Should().Equal("--treenode-filter", "/Shop.Tests/Shop.Tests/ShippingTests/Ships");
        runOptions.Note.Should().BeNull();
    }

    [Test]
    public void GetRunOptions_When_NoTestIsImpacted_Then_TheRunShouldSelectNoTestAndSucceed()
    {
        var result = Analyze("\"not used\"", "\"unused\"");

        var runOptions = GetRunOptions(new TUnitEntryPointPlugin(), result);

        runOptions.Arguments.Should().Equal("--treenode-filter", "/-/-/-/-", "--ignore-exit-code", "8");
    }

    [Test]
    public void GetRunOptions_When_EveryTestIsImpacted_Then_TheFilterShouldSelectEveryTest()
    {
        var runOptions = new TUnitEntryPointPlugin().GetRunOptions(null, [])!;

        runOptions.Arguments.Should().Equal("--treenode-filter", "/*/*/*/*");
    }

    [Test]
    public void GetRunOptions_When_TheDiscoveredTestsAreGiven_Then_EachVariationOfTheImpactedTestsAndEachUnknownTestShouldBeSelected()
    {
        var path = WriteDiscoveredTests(
            ("Shop.Tests.OrderTests.1.1.Places(System.Int32).1.1.0", "Shop.Tests", "OrderTests", "Places"),
            ("Shop.Tests.OrderTests.1.1.Places(System.Int32).2.1.0", "Shop.Tests", "OrderTests", "Places"),
            ("Shop.Tests.OrderTests.1.1.Cancels.1.1.0", "Shop.Tests", "OrderTests", "Cancels"),
            ("Shop.Tests.ShippingTests(System.String).1.1.Ships.1.1.0", "Shop.Tests", "ShippingTests(x)", "Ships"),
            ("Shop.Tests.RepositoryTests<System.Int32>.1.1.Saves.1.1.0", "Shop.Tests", "RepositoryTests`1", "Saves"),
            ("Shop.Tests.RegisteredTests.0.0.Registers.0.1.0", "Shop.Tests", "RegisteredTests", "Registers"));
        try
        {
            var result = Analyze("\"placed\"", "\"place\"");

            var runOptions = GetRunOptions((TUnitEntryPointPlugin)new TUnitEntryPointPlugin().Create(path).Value!, result);

            // A test that the analysis does not know, such as one that a test source registers, could be impacted by any change.
            runOptions.Arguments.Should().Equal(
                "--filter-uid",
                "Shop.Tests.OrderTests.1.1.Places(System.Int32).1.1.0",
                "Shop.Tests.OrderTests.1.1.Places(System.Int32).2.1.0",
                "Shop.Tests.RegisteredTests.0.0.Registers.0.1.0");
            runOptions.Note.Should().Contain("1 discovered test is not known to the analysis").And.Contain("Shop.Tests.RegisteredTests.0.0.Registers.0.1.0");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void GetRunOptions_When_AnImpactedTestWasNotDiscovered_Then_TheTestsShouldBeSelectedByTheirNames()
    {
        var path = WriteDiscoveredTests(("Shop.Tests.OrderTests.1.1.Cancels.1.1.0", "Shop.Tests", "OrderTests", "Cancels"));
        try
        {
            var result = Analyze("\"shipped\"", "\"ship\"");

            var runOptions = GetRunOptions((TUnitEntryPointPlugin)new TUnitEntryPointPlugin().Create(path).Value!, result);

            // The discovered tests may come from another build than the one that was analyzed, so the impacted tests could otherwise be left out.
            runOptions.Arguments.Should().Equal("--treenode-filter", "/Shop.Tests/Shop.Tests/ShippingTests/Ships");
            runOptions.Note.Should().Contain("1 impacted test is not among the discovered tests").And.Contain("/Shop.Tests/Shop.Tests/ShippingTests/Ships");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Create_When_TheOutputOfABuildWithBracesComesBeforeTheTests_Then_TheTestsShouldBeRead()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                Program.cs(3,1): warning CS0618: 'Old' is obsolete: 'Use Options { Strict = true } instead'
                {
                  "schemaVersion": 1,
                  "tests": [ { "uid": "Shop.Tests.OrderTests.1.1.Cancels.1.1.0", "type": { "namespace": "Shop.Tests", "typeName": "OrderTests", "methodName": "Cancels" } } ]
                }
                """);

            var result = new TUnitEntryPointPlugin().Create(path);

            result.IsSuccess.Should().BeTrue(result.Error);
            ((TUnitEntryPointPlugin)result.Value!).DiscoveredTests!.Value.Should().Equal(new TUnitDiscoveredTest("Shop.Tests.OrderTests.1.1.Cancels.1.1.0", "Shop.Tests", "OrderTests", "Cancels"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Create_When_TheFileIsNoListOfTests_Then_ResultShouldBeWhatIsWrong()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{ \"schemaVersion\": 1 }");

            var result = new TUnitEntryPointPlugin().Create(path);

            result.IsSuccess.Should().BeFalse();
            result.Error.Should().Contain("has no 'tests'");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ImpactAnalysisResult Analyze(string was, string now)
    {
        return TUnitCodeBase.Analyze(Source, was, now);
    }

    private static RunOptions GetRunOptions(TUnitEntryPointPlugin plugin, ImpactAnalysisResult result)
    {
        return plugin.GetRunOptions(result.ImpactedEntryPoints.Select(x => x.EntryPoint).ToArray(), result.EntryPoints.ToArray())!;
    }

    private static string WriteDiscoveredTests(params (string Uid, string Namespace, string TypeName, string MethodName)[] tests)
    {
        var path = Path.GetTempFileName();
        var json = string.Join(",", tests.Select(x => $$"""{ "uid": "{{x.Uid}}", "type": { "namespace": "{{x.Namespace}}", "typeName": "{{x.TypeName}}", "methodName": "{{x.MethodName}}" } }"""));
        File.WriteAllText(path, $$"""{ "schemaVersion": 1, "tests": [{{json}}] }""");
        return path;
    }
}
