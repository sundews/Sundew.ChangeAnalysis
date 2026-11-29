// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ReferenceImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using AwesomeAssertions;

/// <summary>
/// Tests that the impact of a change reaches the entry points through the ways code can reference a member:
/// by naming it, and by the calls that the compiler makes on behalf of the code.
/// </summary>
public class ReferenceImpactFixture
{
    private const string Money = """
        public readonly struct Money
        {
            public Money(int amount)
            {
                this.Amount = amount;
            }

            public int Amount { get; }

            public static Money operator +(Money left, Money right)
            {
                return new Money(left.Amount + right.Amount);
            }

            public static Money operator -(Money money)
            {
                return new Money(0 - money.Amount);
            }

            public static implicit operator Money(int amount)
            {
                return new Money(amount);
            }

            public static explicit operator int(Money money)
            {
                return money.Amount;
            }

            public static bool operator true(Money money)
            {
                return money.Amount > 0;
            }

            public static bool operator false(Money money)
            {
                return money.Amount < 1;
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void Adds()
            {
                var sum = new Money(1) + new Money(2);
            }

            [EntryPoint]
            public void AddsAndAssigns()
            {
                var sum = new Money(1);
                sum += new Money(2);
            }

            [EntryPoint]
            public void Negates()
            {
                var negated = -new Money(1);
            }

            [EntryPoint]
            public void ConvertsImplicitly()
            {
                Money money = 5;
            }

            [EntryPoint]
            public void ConvertsArgument()
            {
                Take(5);
            }

            [EntryPoint]
            public Money ConvertsReturnValue()
            {
                return 5;
            }

            [EntryPoint]
            public void ConvertsExplicitly()
            {
                var amount = (int)new Money(1);
            }

            [EntryPoint]
            public void Checks()
            {
                if (new Money(1))
                {
                }
            }

            [EntryPoint]
            public void Other()
            {
                var money = new Money(1);
            }

            private static void Take(Money money)
            {
            }
        }
        """;

    private const string Patterns = """
        public class Countdown
        {
            public Enumerator GetEnumerator()
            {
                return new Enumerator();
            }

            public class Enumerator
            {
                private int current = 3;

                public int Current => this.current;

                public bool MoveNext()
                {
                    return --this.current > 0;
                }
            }
        }

        public class Signal
        {
            public SignalAwaiter GetAwaiter()
            {
                return new SignalAwaiter();
            }
        }

        public class SignalAwaiter : System.Runtime.CompilerServices.INotifyCompletion
        {
            public bool IsCompleted => true;

            public int GetResult()
            {
                return 7;
            }

            public void OnCompleted(Action continuation)
            {
                continuation();
            }
        }

        public class Pair
        {
            public void Deconstruct(out int first, out int second)
            {
                first = 1;
                second = 2;
            }
        }

        public ref struct Scope
        {
            public void Dispose()
            {
                Console.WriteLine("disposed");
            }
        }

        public class Bag : IEnumerable
        {
            private readonly List<int> items = new();

            public int this[int index]
            {
                get { return this.items[index]; }
            }

            public void Add(int item)
            {
                this.items.Add(item);
            }

            public IEnumerator GetEnumerator()
            {
                return this.items.GetEnumerator();
            }
        }

        public class Box
        {
        }

        public static class BoxExtensions
        {
            public static Box Select(this Box box, Func<int, int> selector)
            {
                return box;
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void Iterates()
            {
                foreach (var number in new Countdown())
                {
                }
            }

            [EntryPoint]
            public async Task Awaits()
            {
                await new Signal();
            }

            [EntryPoint]
            public void Deconstructs()
            {
                var (first, second) = new Pair();
            }

            [EntryPoint]
            public void MatchesPositions()
            {
                var isMatch = new Pair() is (1, 2);
            }

            [EntryPoint]
            public void UsesDeclaration()
            {
                using var scope = new Scope();
            }

            [EntryPoint]
            public void UsesStatement()
            {
                using (new Scope())
                {
                }
            }

            [EntryPoint]
            public void InitializesCollection()
            {
                var bag = new Bag { 1, 2 };
            }

            [EntryPoint]
            public void Indexes()
            {
                var item = new Bag()[0];
            }

            [EntryPoint]
            public void Queries()
            {
                var result = from value in new Box() select value + 1;
            }

            [EntryPoint]
            public void Other()
            {
                var countdown = new Countdown();
                var signal = new Signal();
                var pair = new Pair();
                var scope = new Scope();
                var bag = new Bag();
                var box = new Box();
            }
        }
        """;

    [Test]
    public void Analyze_When_MethodChanged_Then_EntryPointsThatCallItThroughOtherMethodsShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public static class Level1
            {
                public static int Run() => Level2.Run();
            }

            public static class Level2
            {
                public static int Run() => Level3.Run();
            }

            public static class Level3
            {
                public static int Run() => 3;
            }

            public static class Unrelated
            {
                public static int Run() => 0;
            }

            public class Tests
            {
                [EntryPoint]
                public void Deep() => Level1.Run();

                [EntryPoint]
                public void Shallow() => Level3.Run();

                [EntryPoint]
                public void Other() => Unrelated.Run();
            }
            """,
            was: "=> 4;",
            now: "=> 3;");

        result.GetImpacted().Should().Equal("Tests.Deep", "Tests.Shallow");
        result.GetPath("Tests.Deep").Should().Equal("Tests.Deep()", "Level1.Run()", "Level2.Run()", "Level3.Run()");
    }

    [Test]
    public void Analyze_When_MethodsCallEachOther_Then_AnalysisShouldEnd()
    {
        var result = TestCodeBase.Analyze(
            """
            public static class Game
            {
                public static int Ping(int count) => count == 0 ? 0 : Pong(count - 1);

                public static int Pong(int count) => count == 0 ? 1 : Ping(count - 1);
            }

            public class Tests
            {
                [EntryPoint]
                public void Plays() => Game.Ping(3);
            }
            """,
            was: "count == 0 ? 2",
            now: "count == 0 ? 1");

        result.GetImpacted().Should().Equal("Tests.Plays");
    }

    [Test]
    public void Analyze_When_AccessorChanged_Then_EntryPointsThatUseThePropertyShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public class Order
            {
                private int total;

                public int Total
                {
                    get { return this.total; }
                    set { this.total = value; }
                }

                public int Count => 1;
            }

            public class Tests
            {
                [EntryPoint]
                public void Reads() => _ = new Order().Total;

                [EntryPoint]
                public void Writes() => new Order().Total = 1;

                [EntryPoint]
                public void Initializes() => _ = new Order { Total = 1 };

                [EntryPoint]
                public void Matches() => _ = new Order() is { Total: 1 };

                [EntryPoint]
                public void Other() => _ = new Order().Count;
            }
            """,
            was: "get { return this.total + 1; }",
            now: "get { return this.total; }");

        result.GetAffected().Should().Equal("Order.Total");
        result.GetImpacted().Should().Equal("Tests.Initializes", "Tests.Matches", "Tests.Reads", "Tests.Writes");
    }

    [Test]
    public void Analyze_When_ConstantChanged_Then_EntryPointsThatUseItShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public static class Limits
            {
                public const int Maximum = 10;
                public const int Minimum = 0;
            }

            public enum Level
            {
                Low = 1,
                High = 2,
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesMaximum() => _ = Limits.Maximum;

                [EntryPoint]
                public void UsesMinimum() => _ = Limits.Minimum;

                [EntryPoint]
                public void UsesLevel() => _ = Level.Low;
            }
            """,
            was: "Maximum = 9;",
            now: "Maximum = 10;");

        result.GetImpacted().Should().Equal("Tests.UsesMaximum");
    }

    [Test]
    public void Analyze_When_MethodIsUsedInLambdaOrLocalFunction_Then_MemberThatContainsItShouldBeImpacted()
    {
        // The name of a member is a text in an assembly. Only another name changes it, and that changes what names the member as well.
        // So from the assemblies the entry point that only names the method is not impacted.
        var result = TestCodeBase.Analyze(
            """
            public static class Helper
            {
                public static int Value() => 1;
            }

            public class Tests
            {
                [EntryPoint]
                public void InLambda()
                {
                    Func<int> get = () => Helper.Value();
                    get();
                }

                [EntryPoint]
                public void InLocalFunction()
                {
                    int Get()
                    {
                        return Helper.Value();
                    }

                    Get();
                }

                [EntryPoint]
                public void AsDelegate()
                {
                    Func<int> get = Helper.Value;
                }

                [EntryPoint]
                public void ByName() => _ = nameof(Helper.Value);

                [EntryPoint]
                public void Other()
                {
                }
            }
            """,
            was: "=> 2;",
            now: "=> 1;",
            new FromAssemblies("Tests.AsDelegate", "Tests.InLambda", "Tests.InLocalFunction"));

        result.GetImpacted().Should().Equal("Tests.AsDelegate", "Tests.ByName", "Tests.InLambda", "Tests.InLocalFunction");
    }

    [Test]
    public void Analyze_When_AddMethodOfCollectionChanged_Then_EntryPointsThatCreateItByACollectionExpressionShouldBeImpacted()
    {
        // The expression names neither the collection nor the method that adds its elements.
        var result = TestCodeBase.Analyze(
            """
            public class Bag : System.Collections.Generic.IEnumerable<int>
            {
                private readonly System.Collections.Generic.List<int> items = new();

                public void Add(int item)
                {
                    this.items.Add(item);
                }

                public System.Collections.Generic.IEnumerator<int> GetEnumerator() => this.items.GetEnumerator();

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();
            }

            public class Tests
            {
                [EntryPoint]
                public void CreatesWithElements() => Take([1, 2]);

                [EntryPoint]
                public void Other()
                {
                }

                private static void Take(Bag bag)
                {
                }
            }
            """,
            was: "this.items.Add(item + 1);",
            now: "this.items.Add(item);");

        result.GetImpacted().Should().Equal("Tests.CreatesWithElements");
    }

    [Test]
    [Arguments("return text + \"?\";", "return text + \"!\";", "Tests.Shouts")]
    [Arguments("return item;", "return this.item;", "Tests.Gets")]
    [Arguments("return default!;", "return value;", "Tests.Converts")]
    public void Analyze_When_ExtensionOrGenericMethodChanged_Then_EntryPointsThatCallItShouldBeImpacted(string was, string now, string expectedEntryPoint)
    {
        var result = TestCodeBase.Analyze(
            """
            public static class TextExtensions
            {
                public static string Shout(this string text)
                {
                    return text + "!";
                }
            }

            public class Box<TItem>
            {
                private readonly TItem item;

                public Box(TItem item)
                {
                    this.item = item;
                }

                public TItem Get()
                {
                    return this.item;
                }

                public static TResult Convert<TResult>(TResult value)
                {
                    return value;
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void Shouts() => "a".Shout();

                [EntryPoint]
                public void Gets() => new Box<int>(1).Get();

                [EntryPoint]
                public void Converts() => Box<string>.Convert(1.5);

                [EntryPoint]
                public void Other() => new Box<int>(1);
            }
            """,
            was,
            now);

        result.GetImpacted().Should().Equal(expectedEntryPoint);
    }

    [Test]
    [Arguments("left.Amount - right.Amount", "left.Amount + right.Amount", new[] { "Tests.Adds", "Tests.AddsAndAssigns" })]
    [Arguments("1 - money.Amount", "0 - money.Amount", new[] { "Tests.Negates" })]
    [Arguments("return new Money(amount + 1);", "return new Money(amount);", new[] { "Tests.ConvertsArgument", "Tests.ConvertsImplicitly", "Tests.ConvertsReturnValue" })]
    [Arguments("return 0;", "return money.Amount;", new[] { "Tests.ConvertsExplicitly" })]
    [Arguments("money.Amount > 1", "money.Amount > 0", new[] { "Tests.Checks" })]
    public void Analyze_When_OperatorChanged_Then_EntryPointsThatTheCompilerMakesCallItShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var result = TestCodeBase.Analyze(Money, was, now);

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    [Arguments("return --this.current > 1;", "return --this.current > 0;", new[] { "Tests.Iterates" })]
    [Arguments("return 8;", "return 7;", new[] { "Tests.Awaits" })]
    [Arguments("second = 3;", "second = 2;", new[] { "Tests.Deconstructs", "Tests.MatchesPositions" })]
    [Arguments("Console.WriteLine(\"done\");", "Console.WriteLine(\"disposed\");", new[] { "Tests.UsesDeclaration", "Tests.UsesStatement" })]
    [Arguments("this.items.Add(item + 1);", "this.items.Add(item);", new[] { "Tests.InitializesCollection" })]
    [Arguments("get { return this.items[0]; }", "get { return this.items[index]; }", new[] { "Tests.Indexes" })]
    [Arguments("return new Box();", "return box;", new[] { "Tests.Queries" })]
    public void Analyze_When_MemberBehindLanguageConstructChanged_Then_EntryPointsThatUseTheConstructShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var result = TestCodeBase.Analyze(Patterns, was, now);

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    public void Analyze_When_EventAccessorChanged_Then_EntryPointsThatSubscribeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public class Button
            {
                private EventHandler? clicked;

                public event EventHandler Clicked
                {
                    add { this.clicked += value; }
                    remove { this.clicked -= value; }
                }

                public void Click()
                {
                    this.clicked?.Invoke(this, EventArgs.Empty);
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void Subscribes()
                {
                    new Button().Clicked += (_, _) => { };
                }

                [EntryPoint]
                public void Other()
                {
                    new Button().Click();
                }
            }
            """,
            was: "add { this.clicked = value; }",
            now: "add { this.clicked += value; }");

        result.GetImpacted().Should().Equal("Tests.Subscribes");
    }

    [Test]
    [Arguments("this.Type = typeof(object);", "this.Type = type;")]
    [Arguments("public sealed class Subject", "public class Subject")]
    public void Analyze_When_AttributeOrItsArgumentChanged_Then_EntryPointsThatHaveTheAttributeShouldBeImpacted(string was, string now)
    {
        var result = TestCodeBase.Analyze(
            """
            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TagAttribute : Attribute
            {
                public TagAttribute(Type type)
                {
                    this.Type = type;
                }

                public Type Type { get; }
            }

            public class Subject
            {
            }

            public class Tests
            {
                [EntryPoint]
                [Tag(typeof(Subject))]
                public void Tagged()
                {
                }

                [EntryPoint]
                public void Other()
                {
                }
            }
            """,
            was,
            now);

        result.GetImpacted().Should().Equal("Tests.Tagged");
    }

    [Test]
    public void Analyze_When_OverriddenMethodChanged_Then_EntryPointsThatCallAnOverrideThatCallsItShouldBeImpacted()
    {
        // An assembly calls a member that can be overridden as the one that declares it first, whatever type it is called on.
        // So from the assemblies the call of an override is a call of the member it overrides.
        var result = TestCodeBase.Analyze(
            """
            public class Shape
            {
                public virtual int Sides()
                {
                    return 0;
                }
            }

            public class Square : Shape
            {
                public override int Sides()
                {
                    return base.Sides() + 4;
                }
            }

            public class Circle : Shape
            {
                public override int Sides()
                {
                    return 1;
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void CallsOverrideThatCallsBase() => new Square().Sides();

                [EntryPoint]
                public void CallsOverrideThatDoesNot() => new Circle().Sides();
            }
            """,
            was: "return -1;",
            now: "return 0;",
            new FromAssemblies("Tests.CallsOverrideThatCallsBase", "Tests.CallsOverrideThatDoesNot"));

        result.GetImpacted().Should().Equal("Tests.CallsOverrideThatCallsBase");
        result.GetPath("Tests.CallsOverrideThatCallsBase").Should().Equal("Tests.CallsOverrideThatCallsBase()", "Square.Sides()", "Shape.Sides()");
    }

    [Test]
    public void Analyze_When_ChangeIsInProjectThatOthersReference_Then_EntryPointsOfTheOtherProjectsShouldBeImpacted()
    {
        var testee = new TestCodeBase()
            .AddProject("Core", ("Clock.cs", "namespace Core; public static class Clock { public static int Hour() { return 12; } public static int Minute() { return 30; } }"))
            .AddProject("App", ["Core"], ("Greeter.cs", "namespace App; public static class Greeter { public static string Greet() { return Core.Clock.Hour() < 12 ? \"Good morning\" : \"Hello\"; } }"))
            .AddProject(
                "App.Tests",
                ["Core", "App"],
                ("GreeterTests.cs", "namespace App.Tests; public class GreeterTests { [EntryPoint] public void Greets() { App.Greeter.Greet(); } [EntryPoint] public void ReadsMinute() { Core.Clock.Minute(); } }"))
            .AddProject("Core.Tests", ["Core"], ("ClockTests.cs", "namespace Core.Tests; public class ClockTests { [EntryPoint] public void ReadsHour() { Core.Clock.Hour(); } }"));

        var result = testee.Analyze(testee.Modified("Core", "Clock.cs", was: "return 11;", now: "return 12;"));

        result.GetImpacted().Should().Equal("ClockTests.ReadsHour", "GreeterTests.Greets");
        result.GetPath("GreeterTests.Greets").Should().Equal("App.Tests.GreeterTests.Greets()", "App.Greeter.Greet()", "Core.Clock.Hour()");
    }
}
