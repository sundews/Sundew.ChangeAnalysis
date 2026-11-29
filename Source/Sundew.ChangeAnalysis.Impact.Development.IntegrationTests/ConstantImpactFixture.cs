// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ConstantImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using AwesomeAssertions;

/// <summary>
/// Tests the impact of changes of constants and members of enums. A compiler replaces them by their values, so an assembly has no trace of what uses them:
/// for an assembly it is found in the sources, by the name of the constant and what it is qualified with. Each test also requires that to give what the compiler knows.
/// </summary>
public class ConstantImpactFixture
{
    private const string Source = """
        public static class Limits
        {
            public const int Maximum = 10;

            public const int Minimum = 0;

            public const int Twice = Maximum * 2;
        }

        public static class Sizes
        {
            public const int Fourfold = Limits.Twice * 2;
        }

        public class Defaults
        {
            public const int Size = 4;
        }

        public class SpecialDefaults : Defaults
        {
            public int GetSize() => Size;

            public class Inner
            {
                public int GetSize() => Size;
            }
        }

        public enum Level
        {
            Low,
            High,
        }

        public static class Levels
        {
            public const int Highest = (int)Level.High;
        }

        public static class Texts
        {
            public const string Reason = "old";
        }

        public class Tests
        {
            [EntryPoint]
            public void UsesMaximum() { var value = Limits.Maximum; }

            [EntryPoint]
            public void UsesMinimum() { var value = Limits.Minimum; }

            [EntryPoint]
            public void UsesConstantOfConstant() { var value = Limits.Twice; }

            [EntryPoint]
            public void UsesConstantOfConstantOfConstant() { var value = Sizes.Fourfold; }

            [EntryPoint]
            public void UsesInPattern() { var text = Environment.ProcessorCount switch { Limits.Maximum => "maximum", _ => "other" }; }

            [EntryPoint]
            public void UsesAsDefaultValue() { WithDefault(); }

            [EntryPoint]
            public void UsesInDerivedType() { new SpecialDefaults().GetSize(); }

            [EntryPoint]
            public void UsesInTypeInsideOfDerivedType() { new SpecialDefaults.Inner().GetSize(); }

            [EntryPoint]
            public void UsesThroughDerivedType() { var value = SpecialDefaults.Size; }

            [EntryPoint]
            public void UsesConstantOfEnumMember() { var value = Levels.Highest; }

            [EntryPoint]
            public void UsesInAttribute() { Old(); }

            [EntryPoint]
            public void HasOtherThingsOfTheSameNames()
            {
                (int Maximum, int Size) pair = (1, 2);
                var High = pair.Maximum + pair.Size;
                var Reason = new { Maximum = High };
            }

            private static int WithDefault(int value = Limits.Maximum) => value;

            [Obsolete(Texts.Reason)]
            private static void Old() { }
        }
        """;

    [Test]
    public void Analyze_When_ConstantChanged_Then_EntryPointsThatUseItsValueShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Maximum = 9;", now: "Maximum = 10;");

        result.GetAffected().Should().Equal("Limits.Maximum");
        result.GetImpacted().Should().Equal(
            "Tests.UsesAsDefaultValue",
            "Tests.UsesConstantOfConstant",
            "Tests.UsesConstantOfConstantOfConstant",
            "Tests.UsesInPattern",
            "Tests.UsesMaximum");
    }

    [Test]
    public void Analyze_When_ConstantThatIsComputedFromAnotherConstantChanged_Then_OnlyEntryPointsThatUseItShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Twice = Maximum * 3;", now: "Twice = Maximum * 2;");

        result.GetImpacted().Should().Equal("Tests.UsesConstantOfConstant", "Tests.UsesConstantOfConstantOfConstant");
    }

    [Test]
    public void Analyze_When_ConstantOfBaseTypeChanged_Then_EntryPointsThatUseItThroughADerivedTypeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Size = 5;", now: "Size = 4;");

        result.GetImpacted().Should().Equal("Tests.UsesInDerivedType", "Tests.UsesInTypeInsideOfDerivedType", "Tests.UsesThroughDerivedType");
    }

    [Test]
    public void Analyze_When_EnumMemberChanged_Then_EntryPointsThatUseAConstantThatIsComputedFromItShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "High = 5,", now: "High,");

        result.GetImpacted().Should().Equal("Tests.UsesConstantOfEnumMember");
    }

    [Test]
    public void Analyze_When_ConstantThatAnAttributeUsesChanged_Then_EntryPointsThatUseWhatHasTheAttributeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Reason = \"new\";", now: "Reason = \"old\";");

        result.GetImpacted().Should().Equal("Tests.UsesInAttribute");
    }

    [Test]
    public void Analyze_When_ConstantIsUsedThroughUsingDirectives_Then_EntryPointsThatUseItShouldBeImpacted()
    {
        const string limits = "namespace Shop; public static class Limits { public const int Maximum = 10; public const int Minimum = 0; }";
        const string imported = """
            using static Shop.Limits;

            public class ImportedTests
            {
                [EntryPoint]
                public void UsesImported() { var value = Maximum; }

                [EntryPoint]
                public void UsesOtherImported() { var value = Minimum; }
            }
            """;
        const string aliased = """
            using Bounds = Shop.Limits;

            public class AliasedTests
            {
                [EntryPoint]
                public void UsesAlias() { var value = Bounds.Maximum; }

                [EntryPoint]
                public void UsesNamespace() { var value = Shop.Limits.Maximum; }
            }
            """;
        const string other = """
            public class OtherTests
            {
                [EntryPoint]
                public void DeclaresTheName() { var Maximum = 1; }
            }
            """;
        var testee = new TestCodeBase()
            .AddProject("Shop", ("Limits.cs", limits))
            .AddProject("Shop.Tests", ["Shop"], ("Imported.cs", imported), ("Aliased.cs", aliased), ("Other.cs", other));

        var result = testee.Analyze(testee.Modified("Shop", "Limits.cs", was: "Maximum = 9;", now: "Maximum = 10;"));

        result.GetImpacted().Should().Equal("AliasedTests.UsesAlias", "AliasedTests.UsesNamespace", "ImportedTests.UsesImported");
    }

    [Test]
    public void Analyze_When_ConstantIsImportedForAllFilesOfAProject_Then_EntryPointsThatUseItShouldBeImpacted()
    {
        const string limits = "namespace Shop; public static class Limits { public const int Maximum = 10; }";
        const string tests = "public class LimitTests { [EntryPoint] public void UsesImported() { var value = Maximum; } [EntryPoint] public void Other() { } }";
        var testee = new TestCodeBase()
            .AddProject("Shop", ("Limits.cs", limits))
            .AddProject("Shop.Tests", ["Shop"], ("Usings.cs", "global using static Shop.Limits;"), ("LimitTests.cs", tests));

        var result = testee.Analyze(testee.Modified("Shop", "Limits.cs", was: "Maximum = 9;", now: "Maximum = 10;"));

        result.GetImpacted().Should().Equal("LimitTests.UsesImported");
    }
}
