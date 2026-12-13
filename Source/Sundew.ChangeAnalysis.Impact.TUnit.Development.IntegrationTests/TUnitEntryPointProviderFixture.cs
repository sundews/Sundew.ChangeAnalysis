// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitEntryPointProviderFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests which TUnit tests are found in a project, and that a test is impacted by what TUnit runs on its behalf.
/// </summary>
public class TUnitEntryPointProviderFixture
{
    [Test]
    public void Analyze_Then_TestsOfTheCodeBaseShouldBeFound()
    {
        var testee = TUnitCodeBase.Create("""
            namespace Shop.Tests.Orders;

            public class OrderTests
            {
                [Test]
                public void Places()
                {
                }

                [Test]
                [Arguments(1)]
                [Arguments(2)]
                public async Task Cancels(int reason)
                {
                    await Task.CompletedTask;
                }

                public void Helper()
                {
                }

                public class Nested
                {
                    [Test]
                    public void Ships()
                    {
                    }
                }
            }

            public abstract class AbstractTests
            {
                [Test]
                public void IsNotRun()
                {
                }
            }
            """);

        var result = testee.Analyze();

        result.EntryPoints.Should().Equal(
            new TUnitTest(new SymbolId("Shop.Tests", "M:Shop.Tests.Orders.OrderTests.Nested.Ships"), "Shop.Tests.Orders.OrderTests+Nested.Ships", "Shop.Tests", "Shop.Tests.Orders", "OrderTests+Nested", "Ships"),
            new TUnitTest(new SymbolId("Shop.Tests", "M:Shop.Tests.Orders.OrderTests.Cancels(System.Int32)"), "Shop.Tests.Orders.OrderTests.Cancels", "Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Cancels"),
            new TUnitTest(new SymbolId("Shop.Tests", "M:Shop.Tests.Orders.OrderTests.Places"), "Shop.Tests.Orders.OrderTests.Places", "Shop.Tests", "Shop.Tests.Orders", "OrderTests", "Places"));
        result.ImpactedEntryPoints.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_ProjectDoesNotReferenceTUnit_Then_NoTestsShouldBeFound()
    {
        var testee = new TUnitCodeBase().AddProject(
            "Shop",
            [],
            false,
            ("Order.cs", "public sealed class TestAttribute : Attribute; public class Order { [Test] public void Place() { } }"));

        var result = testee.Analyze();

        result.EntryPoints.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_ClassInheritsTests_Then_TestsOfItsBaseClassesShouldBeTestsOfTheClass()
    {
        var result = TUnitCodeBase.Analyze(
            """
            public abstract class RepositoryTests
            {
                [Test]
                public void Saves()
                {
                    this.Save();
                }

                [Test]
                public virtual void Loads()
                {
                }

                protected abstract void Save();
            }

            [InheritsTests]
            public class SqlRepositoryTests : RepositoryTests
            {
                [Test]
                public override void Loads()
                {
                }

                protected override void Save()
                {
                    Console.WriteLine("sql");
                }
            }

            [InheritsTests]
            public class MemoryRepositoryTests : RepositoryTests
            {
                protected override void Save()
                {
                    Console.WriteLine("memory");
                }
            }

            public class FileRepositoryTests : RepositoryTests
            {
                [Test]
                public void Deletes()
                {
                }

                protected override void Save()
                {
                }
            }
            """,
            was: "Console.WriteLine(\"mssql\");",
            now: "Console.WriteLine(\"sql\");");

        result.EntryPoints.Select(x => x.Name).Should().Equal(
            "FileRepositoryTests.Deletes",
            "MemoryRepositoryTests.Loads",
            "MemoryRepositoryTests.Saves",
            "SqlRepositoryTests.Loads",
            "SqlRepositoryTests.Saves");
        result.EntryPoints.OfType<TUnitTest>().Single(x => x.Name == "SqlRepositoryTests.Loads").Symbol.Id.Should().Be("M:SqlRepositoryTests.Loads");
        result.EntryPoints.OfType<TUnitTest>().Single(x => x.Name == "MemoryRepositoryTests.Loads").Symbol.Id.Should().Be("M:RepositoryTests.Loads");

        // The test calls an abstract method, so it is impacted for every class that inherits it, by a change of any implementation.
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("MemoryRepositoryTests.Saves", "SqlRepositoryTests.Saves");
    }

    [Test]
    public void Analyze_When_WhatATestReferencesChanged_Then_OnlyThatTestShouldBeImpacted()
    {
        var testee = new TUnitCodeBase()
            .AddProject("Shop", [], false, ("Calculator.cs", "namespace Shop; public class Calculator { public int Add(int left, int right) { return left + right; } public int Subtract(int left, int right) { return left - right; } }"))
            .AddProject(
                TUnitCodeBase.TestsName,
                ["Shop"],
                true,
                (TUnitCodeBase.TestsFileName, """
                    namespace Shop.Tests;

                    public class CalculatorTests
                    {
                        private readonly Calculator testee = new Calculator();

                        [Test]
                        public void Add_Then_ResultShouldBeSum()
                        {
                            this.testee.Add(1, 2);
                        }

                        [Test]
                        public void Subtract_Then_ResultShouldBeDifference()
                        {
                            this.testee.Subtract(2, 1);
                        }
                    }
                    """));

        var result = testee.Analyze(testee.Modified("Shop", "Calculator.cs", was: "return right + left;", now: "return left + right;"));

        var impactedTest = result.ImpactedEntryPoints.Single();
        impactedTest.EntryPoint.Should().BeOfType<TUnitTest>().Which.TreeNodeFilter.Should().Be("/Shop.Tests/Shop.Tests/CalculatorTests/Add_Then_ResultShouldBeSum");
        impactedTest.Path.Select(x => x.Symbol.Name).Should().Equal("Shop.Tests.CalculatorTests.Add_Then_ResultShouldBeSum()", "Shop.Calculator.Add(int, int)");
    }

    [Test]
    [Arguments("this.seed = 2;", "this.seed = 1;", new[] { "CounterTests.First", "CounterTests.Second", "DerivedCounterTests.First", "DerivedCounterTests.Second", "DerivedCounterTests.Third" })]
    [Arguments("= Defaults.Size() + 1;", "= Defaults.Size();", new[] { "CounterTests.First", "CounterTests.Second", "DerivedCounterTests.First", "DerivedCounterTests.Second", "DerivedCounterTests.Third" })]
    [Arguments("=> 20;", "=> 10;", new[] { "CounterTests.First", "CounterTests.Second", "DerivedCounterTests.First", "DerivedCounterTests.Second", "DerivedCounterTests.Third" })]
    [Arguments("Console.WriteLine(\"done\");", "Console.WriteLine(\"disposed\");", new[] { "DerivedCounterTests.First", "DerivedCounterTests.Second", "DerivedCounterTests.Third" })]
    public void Analyze_When_WhatCreatesOrDisposesTheTestClassChanged_Then_AllTestsOfTheClassShouldBeImpacted(string was, string now, string[] expectedTests)
    {
        var result = TUnitCodeBase.Analyze(
            """
            public static class Defaults
            {
                public static int Size() => 10;
            }

            public class CounterTests
            {
                private readonly int size = Defaults.Size();
                private readonly int seed;

                public CounterTests()
                {
                    this.seed = 1;
                }

                [Test]
                public void First()
                {
                }

                [Test]
                public void Second()
                {
                }
            }

            [InheritsTests]
            public class DerivedCounterTests : CounterTests, IDisposable
            {
                [Test]
                public void Third()
                {
                }

                public void Dispose()
                {
                    Console.WriteLine("disposed");
                }
            }

            public class OtherTests
            {
                [Test]
                public void Fourth()
                {
                }
            }
            """,
            was,
            now);

        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal(expectedTests);
    }

    [Test]
    [Arguments("Console.WriteLine(\"before each\");", "Console.WriteLine(\"before test\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third", "HookTests.First" })]
    [Arguments("Console.WriteLine(\"after each\");", "Console.WriteLine(\"after test\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third", "HookTests.First" })]
    [Arguments("Console.WriteLine(\"before all\");", "Console.WriteLine(\"before class\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third", "HookTests.First" })]
    [Arguments("Console.WriteLine(\"derived\");", "Console.WriteLine(\"before derived test\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third" })]
    [Arguments("Console.WriteLine(\"assembly\");", "Console.WriteLine(\"before assembly\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third", "HookTests.First", "OtherTests.Second" })]
    [Arguments("Console.WriteLine(\"every\");", "Console.WriteLine(\"before every test\");", new[] { "DerivedHookTests.First", "DerivedHookTests.Third", "HookTests.First", "OtherTests.Second" })]
    [Arguments("Console.WriteLine(\"no hook\");", "Console.WriteLine(\"not a hook\");", new string[0])]
    public void Analyze_When_HookChanged_Then_TestsItRunsForShouldBeImpacted(string was, string now, string[] expectedTests)
    {
        var result = TUnitCodeBase.Analyze(
            """
            public class HookTests
            {
                [Before(HookType.Class)]
                public static void BeforeClass()
                {
                    Console.WriteLine("before class");
                }

                [Before(HookType.Test)]
                public void BeforeTest()
                {
                    Console.WriteLine("before test");
                }

                [After(HookType.Test)]
                public void AfterTest()
                {
                    Console.WriteLine("after test");
                }

                [Test]
                public void First()
                {
                }

                public void NotAHook()
                {
                    Console.WriteLine("not a hook");
                }
            }

            [InheritsTests]
            public class DerivedHookTests : HookTests
            {
                [Before(HookType.Test)]
                public void BeforeDerivedTest()
                {
                    Console.WriteLine("before derived test");
                }

                [Test]
                public void Third()
                {
                }
            }

            public class OtherTests
            {
                [Test]
                public void Second()
                {
                }
            }

            public static class GlobalHooks
            {
                [Before(HookType.Assembly)]
                public static void BeforeAssembly()
                {
                    Console.WriteLine("before assembly");
                }

                [BeforeEvery(HookType.Test)]
                public static void BeforeEveryTest()
                {
                    Console.WriteLine("before every test");
                }
            }
            """,
            was,
            now);

        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal(expectedTests);
    }

    [Test]
    public void Analyze_When_HookChanged_Then_PathShouldShowThatTheTestDependsOnTheHook()
    {
        var result = TUnitCodeBase.Analyze(
            """
            public static class Database
            {
                public static void Reset()
                {
                    Console.WriteLine("reset");
                }
            }

            public class OrderTests
            {
                [Before(HookType.Test)]
                public void BeforeTest()
                {
                    Database.Reset();
                }

                [Test]
                public void Places()
                {
                }
            }
            """,
            was: "Console.WriteLine(\"clear\");",
            now: "Console.WriteLine(\"reset\");");

        result.ImpactedEntryPoints.Single().Path.Select(x => (x.Symbol.Name, x.Cause)).Should().Equal(
            ("OrderTests.Places()", ImpactCause._Dependency),
            ("OrderTests.BeforeTest()", ImpactCause._Reference),
            ("Database.Reset()", ImpactCause._Changed(SymbolChangeKind.Modified, TUnitCodeBase.GetPath(TUnitCodeBase.TestsName, TUnitCodeBase.TestsFileName))));
    }

    [Test]
    public void Analyze_When_GlobalHookOfAReferencedProjectChanged_Then_TestsOfTheProjectsThatReferenceItShouldBeImpacted()
    {
        var testee = new TUnitCodeBase()
            .AddProject(
                "Shop.Testing",
                [],
                true,
                ("Hooks.cs", """
                    public static class Hooks
                    {
                        [BeforeEvery(HookType.Test)]
                        public static void BeforeEveryTest()
                        {
                            Console.WriteLine("before every test");
                        }

                        [Before(HookType.Assembly)]
                        public static void BeforeAssembly()
                        {
                            Console.WriteLine("before assembly");
                        }
                    }
                    """))
            .AddProject(TUnitCodeBase.TestsName, ["Shop.Testing"], true, (TUnitCodeBase.TestsFileName, "public class OrderTests { [Test] public void Places() { } }"))
            .AddProject("Other.Tests", [], true, ("OtherTests.cs", "public class OtherTests { [Test] public void Runs() { } }"));

        var result = testee.Analyze(testee.Modified("Shop.Testing", "Hooks.cs", was: "\"every\"", now: "\"before every test\""));
        var resultOfAssemblyHook = testee.Analyze(testee.Modified("Shop.Testing", "Hooks.cs", was: "\"assembly\"", now: "\"before assembly\""));

        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("OrderTests.Places");
        resultOfAssemblyHook.ImpactedEntryPoints.Should().BeEmpty();
    }

    [Test]
    [Arguments("yield return 3;", "yield return 1;", new[] { "DataTests.UsesNameOfSource", "DataTests.UsesNamedSource" })]
    [Arguments("yield return 4;", "yield return 2;", new[] { "DataTests.UsesSourceOfOtherClass", "DataTests.UsesSourceOfOtherClassByTypeArgument" })]
    [Arguments("this.Value = 6;", "this.Value = 5;", new[] { "DataTests.UsesClassSource", "FixtureTests.First", "FixtureTests.Second", "InjectedTests.Third" })]
    [Arguments("return 8;", "return 7;", new[] { "InjectedTests.Third" })]
    public void Analyze_When_DataSourceChanged_Then_TestsThatUseItShouldBeImpacted(string was, string now, string[] expectedTests)
    {
        var result = TUnitCodeBase.Analyze(
            """
            public class SharedData
            {
                public static IEnumerable<int> Numbers()
                {
                    yield return 2;
                }
            }

            public class Fixture
            {
                public Fixture()
                {
                    this.Value = 5;
                }

                public int Value { get; }
            }

            public class DataTests
            {
                public static IEnumerable<int> Numbers()
                {
                    yield return 1;
                }

                [Test]
                [MethodDataSource("Numbers")]
                public void UsesNamedSource(int number)
                {
                }

                [Test]
                [MethodDataSource(nameof(Numbers))]
                public void UsesNameOfSource(int number)
                {
                }

                [Test]
                [MethodDataSource(typeof(SharedData), "Numbers")]
                public void UsesSourceOfOtherClass(int number)
                {
                }

                [Test]
                [MethodDataSource<SharedData>("Numbers")]
                public void UsesSourceOfOtherClassByTypeArgument(int number)
                {
                }

                [Test]
                [ClassDataSource<Fixture>]
                public void UsesClassSource(Fixture fixture)
                {
                }

                [Test]
                public void UsesNoSource()
                {
                }
            }

            [ClassDataSource<Fixture>]
            public class FixtureTests(Fixture fixture)
            {
                [Test]
                public void First()
                {
                }

                [Test]
                public void Second()
                {
                }
            }

            public class InjectedTests
            {
                public static int Seed()
                {
                    return 7;
                }

                [ClassDataSource<Fixture>]
                public required Fixture Fixture { get; init; }

                [MethodDataSource("Seed")]
                public required int Number { get; init; }

                [Test]
                public void Third()
                {
                }
            }
            """,
            was,
            now);

        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal(expectedTests);
    }

    [Test]
    public void Analyze_When_ClassInheritsTestsOfABaseClassOfAnotherProject_Then_TheTestsShouldBeRunByTheAssemblyOfTheClass()
    {
        var testee = new TUnitCodeBase()
            .AddProject(
                "Shop.Testing",
                [],
                true,
                ("RepositoryTests.cs", """
                    public abstract class RepositoryTests
                    {
                        [Test]
                        public void Saves()
                        {
                            Console.WriteLine("save");
                        }
                    }
                    """))
            .AddProject(TUnitCodeBase.TestsName, ["Shop.Testing"], true, (TUnitCodeBase.TestsFileName, "[InheritsTests] public class SqlRepositoryTests : RepositoryTests { }"));

        var result = testee.Analyze(testee.Modified("Shop.Testing", "RepositoryTests.cs", was: "\"saved\"", now: "\"save\""));

        // The test method is declared by the base class, but the test is one of the class that inherits it, which its assembly runs.
        var test = result.EntryPoints.OfType<TUnitTest>().Should().ContainSingle().Subject;
        test.Name.Should().Be("SqlRepositoryTests.Saves");
        test.Symbol.Assembly.Should().Be("Shop.Testing");
        test.Assembly.Should().Be(TUnitCodeBase.TestsName);
        test.TreeNodeFilter.Should().Be("/Shop.Tests/*/SqlRepositoryTests/Saves");
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Assembly).Should().Equal(TUnitCodeBase.TestsName);
    }

    [Test]
    [Arguments("TestMethodArguments = [3]", "TestMethodArguments = [2]", new[] { "Shop.Tests.OrderTests.Places", "Shop.Tests.Shipping.Ships" })]
    [Arguments("Console.WriteLine(\"kind\");", "Console.WriteLine(kind);", new[] { "Shop.Tests.OrderTests.Places", "Shop.Tests.Shipping.Ships" })]
    [Arguments("Console.WriteLine(\"help\");", "Console.WriteLine(\"helps\");", new[] { "Shop.Tests.OrderTests.Places", "Shop.Tests.Shipping.Ships" })]
    public void Analyze_When_ADynamicTestBuilderAddsTests_Then_TheTestsShouldBeTheMethodsItsExpressionsCall(string was, string now, string[] expectedTests)
    {
        var result = TUnitCodeBase.Analyze(
            """
            #pragma warning disable TUnitWIP0001
            namespace Shop.Tests;

            public class OrderTests
            {
                public void Places(int quantity)
                {
                    Console.WriteLine(quantity);
                }

                public void Helps()
                {
                    Console.WriteLine("helps");
                }

                [DynamicTestBuilder]
                public void Build(DynamicTestBuilderContext context)
                {
                    this.Helps();
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places(1), TestMethodArguments = [1] });
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places(2), TestMethodArguments = [2] });
                    context.AddTest(new DynamicTest<Shipping> { TestMethod = x => x.Ships(DynamicTestHelper.Argument<string>()), TestMethodArguments = ["parcel"] });
                }
            }

            public class Shipping
            {
                public void Ships(string kind)
                {
                    Console.WriteLine(kind);
                }
            }
            """,
            was,
            now);

        // The builder is no test. Its tests are run by the paths of the methods they call, and a change of the builder impacts them.
        // The builder references the methods of all its tests, so a change of what one of them reaches impacts every test of the builder.
        result.EntryPoints.OfType<TUnitTest>().Select(x => x.TreeNodeFilter).Should().Equal("/Shop.Tests/Shop.Tests/OrderTests/Places", "/Shop.Tests/Shop.Tests/Shipping/Ships");
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal(expectedTests);
    }

    [Test]
    public void Analyze_When_ADynamicTestBuilderIsAsync_Then_TheTestsShouldBeFoundInItsStateMachine()
    {
        var result = TUnitCodeBase.Analyze(
            """
            #pragma warning disable TUnitWIP0001
            public class OrderTests
            {
                public void Places()
                {
                    Console.WriteLine("place");
                }

                [DynamicTestBuilder]
                public async Task Build(DynamicTestBuilderContext context)
                {
                    await Task.Yield();
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places() });
                }
            }
            """,
            was: "\"placed\"",
            now: "\"place\"");

        result.EntryPoints.Select(x => x.Name).Should().Equal("OrderTests.Places");
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("OrderTests.Places");
    }

    [Test]
    public void Analyze_When_TheTestsOfADynamicTestBuilderAreNotFound_Then_TheBuilderShouldStandForEveryTestOfTheTestProject()
    {
        var result = TUnitCodeBase.Analyze(
            """
            #pragma warning disable TUnitWIP0001
            namespace Shop.Tests;

            public class OrderTests
            {
                public void Places()
                {
                }

                [DynamicTestBuilder]
                public void Build(DynamicTestBuilderContext context)
                {
                    Add(context);
                }

                private static void Add(DynamicTestBuilderContext context)
                {
                    Console.WriteLine("add");
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places() });
                }
            }
            """,
            was: "\"added\"",
            now: "\"add\"");

        // The builder creates its tests in another method, which is given the context of the builder and is not followed.
        var test = result.EntryPoints.OfType<TUnitTest>().Should().ContainSingle().Subject;
        test.Name.Should().Be("Shop.Tests.OrderTests.Build");
        test.TreeNodeFilter.Should().Be("/*/*/*/*");
        test.Assembly.Should().Be(TUnitCodeBase.TestsName);
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("Shop.Tests.OrderTests.Build");
    }

    [Test]
    public void Analyze_When_TheExpressionOfADynamicTestCallsMembersInItsArguments_Then_OnlyTheMethodItCallsShouldBeATest()
    {
        var result = TUnitCodeBase.Analyze(
            """
            #pragma warning disable TUnitWIP0001
            public abstract class RepositoryTests
            {
                public int Count => 2;

                public int GetCount()
                {
                    return 1;
                }

                public void Saves(int count)
                {
                    Console.WriteLine("save");
                }

                public void Loads(int count)
                {
                }
            }

            public class SqlRepositoryTests : RepositoryTests
            {
                [DynamicTestBuilder]
                public void Build(DynamicTestBuilderContext context)
                {
                    context.AddTest(new DynamicTest<SqlRepositoryTests> { TestMethod = x => x.Saves(x.GetCount()) });
                    context.AddTest(new DynamicTest<MemoryRepositoryTests> { TestMethod = x => x.Loads(x.Count) });
                }
            }

            public class MemoryRepositoryTests : RepositoryTests
            {
            }
            """,
            was: "\"saved\"",
            now: "\"save\"");

        // Each dynamic test is a test of its own class, and of the method that its expression calls itself.
        result.EntryPoints.OfType<TUnitTest>().Select(x => x.TreeNodeFilter).Should().Equal("/Shop.Tests/*/MemoryRepositoryTests/Loads", "/Shop.Tests/*/SqlRepositoryTests/Saves");
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("MemoryRepositoryTests.Loads", "SqlRepositoryTests.Saves");
    }

    [Test]
    public void Analyze_When_ADynamicTestBuilderCreatesTestsInLambdasAndLocalFunctions_Then_TheyShouldBeFound()
    {
        var result = TUnitCodeBase.Analyze(
            """
            #pragma warning disable TUnitWIP0001
            public class OrderTests
            {
                public void Places(int quantity)
                {
                    Console.WriteLine("place");
                }

                public void Ships()
                {
                }

                [DynamicTestBuilder]
                public void Build(DynamicTestBuilderContext context)
                {
                    new List<int> { 1, 2 }.ForEach(quantity => context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places(quantity) }));
                    AddShipping();

                    void AddShipping()
                    {
                        context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Ships() });
                    }
                }
            }
            """,
            was: "\"placed\"",
            now: "\"place\"");

        result.EntryPoints.Select(x => x.Name).Should().Equal("OrderTests.Places", "OrderTests.Ships");
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("OrderTests.Places", "OrderTests.Ships");
    }

    [Test]
    [Arguments("Add(context);", "Shop.Tests.OrderTests.Build")]
    [Arguments("context.AddTest(new DynamicTest<OrderTests> { TestMethod = Shipping });", "Shop.Tests.OrderTests.Build")]
    [Arguments("context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => Console.WriteLine(x) });", "Shop.Tests.OrderTests.Build")]
    [Arguments("new Adder(context);", "Shop.Tests.OrderTests.Build")]
    [Arguments("Action<DynamicTestBuilderContext> add = Add; add(context);", "Shop.Tests.OrderTests.Build")]
    [Arguments("context.AddTest(Create());", "Shop.Tests.OrderTests.Build")]
    [Arguments("AddShipping<OrderTests>(); void AddShipping<TTests>() where TTests : OrderTests => context.AddTest(new DynamicTest<TTests> { TestMethod = x => x.Ships() });", "Shop.Tests.OrderTests.Build")]
    [Arguments("context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Ships() });", null)]
    [Arguments("Enumerable.Range(1, 2).ToList().ForEach(_ => context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Ships() }));", null)]
    public void Analyze_When_SomeTestsOfADynamicTestBuilderAreNotFound_Then_TheBuilderShouldAlsoStandForEveryTestOfTheTestProject(string addition, string? expectedBuilder)
    {
        var result = TUnitCodeBase.Create(
            $$"""
            #pragma warning disable TUnitWIP0001
            namespace Shop.Tests;

            using System.Linq.Expressions;

            public class OrderTests
            {
                private static readonly Expression<Action<OrderTests>> Shipping = x => x.Ships();

                public void Places()
                {
                }

                public void Ships()
                {
                }

                [DynamicTestBuilder]
                public void Build(DynamicTestBuilderContext context)
                {
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Places() });
                    {{addition}}
                }

                private static void Add(DynamicTestBuilderContext context)
                {
                    context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Ships() });
                }

                private static DynamicTest<OrderTests> Create()
                {
                    return new DynamicTest<OrderTests> { TestMethod = x => x.Ships() };
                }

                private sealed class Adder
                {
                    public Adder(DynamicTestBuilderContext context)
                    {
                        context.AddTest(new DynamicTest<OrderTests> { TestMethod = x => x.Ships() });
                    }
                }
            }
            """).Analyze();

        // Code of the code base that the builder uses can create tests, and a test class that is a type parameter can be any class, so the builder stands for every test too. Code of .NET does not.
        string[] expectedTests = expectedBuilder == null ? ["Shop.Tests.OrderTests.Places", "Shop.Tests.OrderTests.Ships"] : [expectedBuilder, "Shop.Tests.OrderTests.Places"];
        result.EntryPoints.Select(x => x.Name).Should().Equal(expectedTests);
    }

    [Test]
    public void Analyze_When_TheTestClassOfADynamicTestIsInAnotherProject_Then_ItsFilterShouldBeThatOfItsAssemblyAndTheTestProjectShouldRunIt()
    {
        var testee = new TUnitCodeBase()
            .AddProject("Shop.Testing", [], true, ("Shipping.cs", "namespace Shop.Testing; public class Shipping { public void Ships() { Console.WriteLine(\"ship\"); } }"))
            .AddProject(
                TUnitCodeBase.TestsName,
                ["Shop.Testing"],
                true,
                (TUnitCodeBase.TestsFileName, """
                    #pragma warning disable TUnitWIP0001
                    public class OrderTests
                    {
                        [DynamicTestBuilder]
                        public void Build(DynamicTestBuilderContext context)
                        {
                            context.AddTest(new DynamicTest<Shop.Testing.Shipping> { TestMethod = x => x.Ships() });
                        }
                    }
                    """));

        var result = testee.Analyze(testee.Modified("Shop.Testing", "Shipping.cs", was: "\"shipped\"", now: "\"ship\""));

        var test = result.EntryPoints.OfType<TUnitTest>().Should().ContainSingle().Subject;
        test.TreeNodeFilter.Should().Be("/Shop.Testing/Shop.Testing/Shipping/Ships");
        test.Assembly.Should().Be(TUnitCodeBase.TestsName);
        result.ImpactedEntryPoints.Select(x => x.EntryPoint.Name).Should().Equal("Shop.Testing.Shipping.Ships");
    }
}
