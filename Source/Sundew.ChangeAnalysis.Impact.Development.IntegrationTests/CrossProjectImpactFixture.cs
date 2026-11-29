// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CrossProjectImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using AwesomeAssertions;

/// <summary>
/// Tests that the impact of a change crosses from a project to the projects that reference it, for every way a project can use another one.
/// When a project is built it sees the other project as an assembly, so these tests are what tells whether the symbols of an assembly
/// are the same symbols as those the sources of the other project declare.
/// </summary>
public class CrossProjectImpactFixture
{
    private const string ShopName = "Shop";
    private const string ShopFileName = "Shop.cs";
    private const string TestsName = "Shop.Tests";
    private const string TestsFileName = "Tests.cs";

    private const string Shop = """
        namespace Shop;

        public record Money(decimal Amount, string Currency);

        public record Animal(string Name);

        public interface IStore
        {
            void Save(string name);

            string Describe() { return "store"; }
        }

        public interface IConverter<TValue>
        {
            TValue Convert(string text);
        }

        public abstract class StoreBase : IStore
        {
            public virtual int Capacity => 10;

            public abstract void Save(string name);

            string IStore.Describe() { return "base"; }
        }

        public class NumberConverter : IConverter<int>
        {
            public int Convert(string text) { return text.Length; }
        }

        public struct Percentage
        {
            public Percentage(int value) { this.Value = value; }

            public int Value { get; set; }

            public static Percentage operator +(Percentage left, Percentage right) { return new Percentage(left.Value + right.Value); }

            public static implicit operator int(Percentage percentage) { return percentage.Value; }

            public void Deconstruct(out int value, out bool isZero) { value = this.Value; isZero = value == 0; }
        }

        public class Catalog
        {
            public const int Maximum = 100;

            public static readonly string Title = "Catalog";

            private readonly Dictionary<string, int> prices = new();

            public event Action Changed { add { } remove { } }

            public int this[string name] { get { return this.prices[name]; } set { this.prices[name] = value; } }

            public TValue Find<TValue>(TValue fallback, ref int count, out bool found, params string[] names) { found = false; return fallback; }

            public (int Low, int High) Range(int? minimum, int[] values) { return (minimum ?? 0, values.Length); }

            public class Entry
            {
                public string Name { get; init; } = string.Empty;
            }
        }

        public static class MoneyExtensions
        {
            extension(Money money)
            {
                public bool IsFree => money.Amount == 0;

                public Money Twice() { return money with { Amount = money.Amount * 2 }; }
            }

            public static string Format(this Money money) { return money.Amount + money.Currency; }
        }

        public enum Level { Low, High }

        public delegate int Rounder(decimal value);

        public static class Zoo
        {
            public static string DescribeDefault() { return Describe(new Animal("Any")); }

            public static string Describe(Animal animal) { return animal.ToString(); }
        }
        """;

    private const string Tests = """
        using Shop;

        public record Dog(string Name, int Age) : Animal(Name);

        public class MemoryStore : StoreBase
        {
            public override int Capacity => 20;

            public override void Save(string name) { }
        }

        public class Tests
        {
            [EntryPoint]
            public void AddsPercentages() { var sum = new Percentage(1) + new Percentage(2); }

            [EntryPoint]
            public void ConvertsPercentage() { int value = new Percentage(1); }

            [EntryPoint]
            public void DeconstructsPercentage() { var (value, isZero) = new Percentage(1); }

            [EntryPoint]
            public void ReadsIndexer() { var price = new Catalog()["a"]; }

            [EntryPoint]
            public void Subscribes() { new Catalog().Changed += () => { }; }

            [EntryPoint]
            public void FindsGeneric() { var count = 0; new Catalog().Find("a", ref count, out _, "b"); }

            [EntryPoint]
            public void GetsRange() { var range = new Catalog().Range(null, []); }

            [EntryPoint]
            public void UsesConstant() { var maximum = Catalog.Maximum; }

            [EntryPoint]
            public void UsesStaticField() { var title = Catalog.Title; }

            [EntryPoint]
            public void CreatesEntry() { var entry = new Catalog.Entry { Name = "a" }; }

            [EntryPoint]
            public void ChecksFree() { var isFree = new Money(0, "EUR").IsFree; }

            [EntryPoint]
            public void Doubles() { var twice = new Money(1, "EUR").Twice(); }

            [EntryPoint]
            public void Formats() { var text = new Money(1, "EUR").Format(); }

            [EntryPoint]
            public void UsesLevel() { var level = Level.High; }

            [EntryPoint]
            public void Rounds() { Rounder rounder = value => (int)value; }

            [EntryPoint]
            public void SavesThroughInterface() { IStore store = new MemoryStore(); store.Save("a"); }

            [EntryPoint]
            public void DescribesThroughInterface() { IStore store = new MemoryStore(); store.Describe(); }

            [EntryPoint]
            public void ReadsCapacity() { StoreBase store = new MemoryStore(); var capacity = store.Capacity; }

            [EntryPoint]
            public void ConvertsNumber() { IConverter<int> converter = new NumberConverter(); converter.Convert("a"); }

            [EntryPoint]
            public void DescribesDefault() { Zoo.DescribeDefault(); }

            [EntryPoint]
            public void CreatesDog() { new Dog("Rex", 3); }
        }
        """;

    [Test]
    [Arguments("left.Value - right.Value", "left.Value + right.Value", new[] { "Tests.AddsPercentages" })]
    [Arguments("return percentage.Value + 1;", "return percentage.Value;", new[] { "Tests.ConvertsPercentage" })]
    [Arguments("isZero = value != 0;", "isZero = value == 0;", new[] { "Tests.DeconstructsPercentage" })]
    [Arguments("return this.prices[name] + 1;", "return this.prices[name];", new[] { "Tests.ReadsIndexer" })]
    [Arguments("add { Console.WriteLine(); }", "add { }", new[] { "Tests.Subscribes" })]
    [Arguments("found = true;", "found = false;", new[] { "Tests.FindsGeneric" })]
    [Arguments("minimum ?? 1", "minimum ?? 0", new[] { "Tests.GetsRange" })]
    [Arguments("Maximum = 99", "Maximum = 100", new[] { "Tests.UsesConstant" })]
    [Arguments("Title = \"Index\"", "Title = \"Catalog\"", new[] { "Tests.UsesStaticField" })]
    [Arguments("= \"none\";", "= string.Empty;", new[] { "Tests.CreatesEntry" })]
    [Arguments("money.Amount <= 0;", "money.Amount == 0;", new[] { "Tests.ChecksFree" })]
    [Arguments("money.Amount * 3", "money.Amount * 2", new[] { "Tests.Doubles" })]
    [Arguments("return money.Currency + money.Amount;", "return money.Amount + money.Currency;", new[] { "Tests.Formats" })]
    [Arguments("Low, High = 5", "Low, High", new[] { "Tests.UsesLevel" })]
    [Arguments("public delegate long Rounder", "public delegate int Rounder", new[] { "Tests.Rounds" })]
    [Arguments("return \"shop\";", "return \"store\";", new[] { "Tests.DescribesThroughInterface" })]
    [Arguments("return \"abstract\";", "return \"base\";", new[] { "Tests.DescribesThroughInterface" })]
    [Arguments("Capacity => 5", "Capacity => 10", new[] { "Tests.ReadsCapacity" })]
    [Arguments("return text.Length + 1;", "return text.Length;", new[] { "Tests.ConvertsNumber" })]
    public void Analyze_When_MemberOfReferencedProjectChanged_Then_EntryPointsThatUseItShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified(ShopName, ShopFileName, was, now));

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    public void Analyze_When_InitializerOfInstanceFieldOfReferencedProjectChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        // The sources name the type to reach its constant and the type inside of it, which uses neither the type nor what its initializers do.
        // An assembly has no trace of that, so it does not take those entry points for impacted.
        var result = testee.Analyze(
            new FromAssemblies("Tests.FindsGeneric", "Tests.GetsRange", "Tests.ReadsIndexer", "Tests.Subscribes", "Tests.UsesStaticField"),
            testee.Modified(ShopName, ShopFileName, "prices = new(5);", "prices = new();"));

        result.GetImpacted().Should().Equal("Tests.CreatesEntry", "Tests.FindsGeneric", "Tests.GetsRange", "Tests.ReadsIndexer", "Tests.Subscribes", "Tests.UsesConstant", "Tests.UsesStaticField");
    }

    [Test]
    [Arguments("public override void Save(string name) { Console.WriteLine(name); }", "public override void Save(string name) { }", new[] { "Tests.SavesThroughInterface" })]
    [Arguments("Capacity => 30", "Capacity => 20", new[] { "Tests.ReadsCapacity" })]
    public void Analyze_When_ImplementationOfAbstractionOfReferencedProjectChanged_Then_EntryPointsThatUseTheAbstractionShouldBeImpacted(string was, string now, string[] expectedEntryPoints)
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified(TestsName, TestsFileName, was, now));

        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    public void Analyze_When_RecordThatDerivesFromRecordOfReferencedProjectChanged_Then_EntryPointsThatUseTheBaseRecordShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        // The members that the compiler declares for a record override those of its base record, which the other project sees as members of an assembly.
        var result = testee.Analyze(testee.Modified(TestsName, TestsFileName, "public record Dog(string Name, int Years)", "public record Dog(string Name, int Age)"));

        result.GetImpacted().Should().Equal("Tests.CreatesDog", "Tests.DescribesDefault");
    }

    [Test]
    public void Analyze_When_RecordOfReferencedProjectChanged_Then_EntryPointsThatUseWhatTheCompilerDeclaresForItShouldBeImpacted()
    {
        var testee = CreateCodeBase();

        var result = testee.Analyze(testee.Modified(ShopName, ShopFileName, "public record Money(decimal Amount, string Code);", "public record Money(decimal Amount, string Currency);"));

        result.GetImpacted().Should().Equal("Tests.ChecksFree", "Tests.Doubles", "Tests.Formats");
    }

    private static TestCodeBase CreateCodeBase()
    {
        return new TestCodeBase()
            .AddProject(ShopName, (ShopFileName, Shop))
            .AddProject(TestsName, [ShopName], (TestsFileName, Tests));
    }
}
