// --------------------------------------------------------------------------------------------------------------------
// <copyright file="LanguageFeatureImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using AwesomeAssertions;

/// <summary>
/// Tests that the analysis follows the newer ways of declaring things in C#: extension blocks, unions, closed types, primary constructors and partial members.
/// </summary>
public class LanguageFeatureImpactFixture
{
    private const string Shapes = """
        public record Circle(double Radius);

        public record Square(double Side);

        public union Shape(Circle, Square);

        public closed record Animal;

        public sealed record Dog(string Name) : Animal;

        public sealed record Cat(string Name) : Animal;

        public static class Describer
        {
            public static double Area(Shape shape)
            {
                return shape switch
                {
                    Circle circle => circle.Radius * circle.Radius * 3,
                    Square square => square.Side * square.Side,
                };
            }

            public static string Sound(Animal animal)
            {
                return animal switch
                {
                    Dog => "woof",
                    Cat => "meow",
                };
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void ComputesArea() => Describer.Area(new Circle(1));

            [EntryPoint]
            public void CreatesCircle() => new Circle(1);

            [EntryPoint]
            public void MakesSound() => Describer.Sound(new Dog("Rex"));

            [EntryPoint]
            public void CreatesCat() => new Cat("Tom");
        }
        """;

    [Test]
    [Arguments("return text + \"?\";", "return text + \"!\";", new[] { "Tests.Shouts" })]
    [Arguments("text.Length == 0;", "text.Trim().Length == 0;", new[] { "Tests.ChecksBlank" })]
    [Arguments("return left.Length;", "return left.Length + right.Length;", new[] { "Tests.Measures" })]
    public void Analyze_When_MemberOfExtensionBlockChanged_Then_EntryPointsThatUseItShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var result = TestCodeBase.Analyze(
            """
            public static class TextExtensions
            {
                extension(string text)
                {
                    public bool IsBlank => text.Trim().Length == 0;

                    public string Shout()
                    {
                        return text + "!";
                    }

                    public static int Measure(string left, string right)
                    {
                        return left.Length + right.Length;
                    }
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void ChecksBlank() => _ = "a".IsBlank;

                [EntryPoint]
                public void Shouts() => "a".Shout();

                [EntryPoint]
                public void Measures() => string.Measure("a", "b");

                [EntryPoint]
                public void Other() => "a".ToUpper();
            }
            """,
            was,
            now);

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    [Arguments("circle.Radius * 3,", "circle.Radius * circle.Radius * 3,", new[] { "Describer.Area(Shape)" }, new[] { "Tests.ComputesArea" })]
    [Arguments("public union Shape(Circle);", "public union Shape(Circle, Square);", new[] { "Shape" }, new[] { "Tests.ComputesArea" })]
    [Arguments("record Circle(int Radius);", "record Circle(double Radius);", new[] { "Circle" }, new[] { "Tests.ComputesArea", "Tests.CreatesCircle" })]
    [Arguments("Dog => \"wuf\",", "Dog => \"woof\",", new[] { "Describer.Sound(Animal)" }, new[] { "Tests.MakesSound" })]
    [Arguments("public abstract record Animal;", "public closed record Animal;", new[] { "Animal" }, new[] { "Tests.CreatesCat", "Tests.MakesSound" })]
    public void Analyze_When_UnionOrClosedTypeOrWhatUsesItChanged_Then_EntryPointsThatUseItShouldBeImpacted(
        string was,
        string now,
        string[] expectedAffectedSymbols,
        string[] expectedEntryPoints)
    {
        var result = TestCodeBase.Analyze(Shapes, was, now);

        result.GetAffected().Should().Equal(expectedAffectedSymbols);
        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    [Arguments("Console.WriteLine(\"start\");", "Console.WriteLine(\"started\");", new[] { "Tests.Starts" })]
    [Arguments("return prefix + \"?\";", "return prefix + \"!\";", new[] { "Tests.Greets" })]
    [Arguments("class Greeter(string prefix, int count)", "class Greeter(string prefix)", new[] { "Tests.Greets", "Tests.Starts" })]
    public void Analyze_When_PartialMemberOrPrimaryConstructorChanged_Then_EntryPointsThatUseItShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var testee = new TestCodeBase().AddProject(
            TestCodeBase.AppName,
            (TestCodeBase.AppFileName, """
                public partial class Greeter(string prefix)
                {
                    public string Greet()
                    {
                        return prefix + "!";
                    }

                    public partial void Start();
                }

                public class Tests
                {
                    [EntryPoint]
                    public void Greets() => new Greeter("Hello").Greet();

                    [EntryPoint]
                    public void Starts() => new Greeter("Hello").Start();

                    [EntryPoint]
                    public void Other() => Console.WriteLine("other");
                }
                """),
            ("Greeter.Start.cs", """
                public partial class Greeter
                {
                    public partial void Start()
                    {
                        Console.WriteLine("started");
                    }
                }
                """));
        var fileName = now.Contains("started", System.StringComparison.Ordinal) ? "Greeter.Start.cs" : TestCodeBase.AppFileName;

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, fileName, was, now));

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }
}
