// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EnumMemberImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests the impact of changes that give members of an enum other values without changing their declarations:
/// a member that is declared without a value counts on from the last member before it that has one, and from zero when there is none.
/// The entry points use the members by their values only, which leaves no trace of the enum in an assembly: what uses a member is then found in the sources.
/// </summary>
public class EnumMemberImpactFixture
{
    private const string Source = """
        public static class Limits
        {
            public const int FirstSize = 10;
        }

        public enum Priority { Low, Normal, High }

        public enum ErrorCode { None, NotFound = 100, Invalid, Timeout, Fatal = 500, Unknown }

        public enum Size { Small = Limits.FirstSize, Medium, Large }

        [Flags]
        public enum Access { None = 0, Read = 1, Write = 2, Execute = 4 }

        public class Tests
        {
            [EntryPoint]
            public void UsesLow() { var value = (int)Priority.Low; }

            [EntryPoint]
            public void UsesNormal() { var value = (int)Priority.Normal; }

            [EntryPoint]
            public void UsesHigh() { var value = (int)Priority.High; }

            [EntryPoint]
            public void UsesNone() { var value = (int)ErrorCode.None; }

            [EntryPoint]
            public void UsesNotFound() { var value = (int)ErrorCode.NotFound; }

            [EntryPoint]
            public void UsesInvalid() { var value = (int)ErrorCode.Invalid; }

            [EntryPoint]
            public void UsesTimeout() { var value = (int)ErrorCode.Timeout; }

            [EntryPoint]
            public void UsesFatal() { var value = (int)ErrorCode.Fatal; }

            [EntryPoint]
            public void UsesUnknown() { var value = (int)ErrorCode.Unknown; }

            [EntryPoint]
            public void UsesSmall() { var value = (int)Size.Small; }

            [EntryPoint]
            public void UsesLarge() { var value = (int)Size.Large; }

            [EntryPoint]
            public void UsesWrite() { var value = (int)Access.Write; }

            [EntryPoint]
            public void UsesExecute() { var value = (int)Access.Execute; }
        }
        """;

    [Test]
    public void Analyze_When_EnumMemberWasAdded_Then_EntryPointsThatUseTheMembersAfterItShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Low, High }", now: "Low, Normal, High }");

        // High was the second member and is the third one now, so it has another value without a change of its own.
        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(("Priority.Normal", SymbolChangeKind.Added), ("Priority.High", SymbolChangeKind.Modified));
        result.GetImpacted().Should().Equal("Tests.UsesHigh", "Tests.UsesNormal");
    }

    [Test]
    public void Analyze_When_EnumMemberWasAddedBeforeAMemberWithAValue_Then_OnlyEntryPointsThatUseTheMembersUpToThatOneShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "NotFound = 100, Timeout,", now: "NotFound = 100, Invalid, Timeout,");

        // Fatal has a value of its own, and Unknown counts on from that one, so neither of them has another value.
        result.GetAffected().Should().Equal("ErrorCode.Invalid", "ErrorCode.Timeout");
        result.GetImpacted().Should().Equal("Tests.UsesInvalid", "Tests.UsesTimeout");
    }

    [Test]
    public void Analyze_When_EnumMemberWasRemoved_Then_EntryPointsThatUseTheMembersAfterItShouldBeImpacted()
    {
        // The sources name the enum to reach its members, which the compiler takes for a use of the enum, and the enum is affected when it loses a member.
        // An assembly has no trace of that: it gives the entry points that use the members that have other values.
        var result = TestCodeBase.Analyze(Source, was: "Low, Lowest, Normal, High }", now: "Low, Normal, High }", new FromAssemblies("Tests.UsesHigh", "Tests.UsesNormal"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(
            ("Priority.Normal", SymbolChangeKind.Modified),
            ("Priority.High", SymbolChangeKind.Modified),
            ("Priority", SymbolChangeKind.Modified));
        result.GetImpacted().Should().Equal("Tests.UsesHigh", "Tests.UsesLow", "Tests.UsesNormal");
    }

    [Test]
    public void Analyze_When_EnumMembersWerePutInAnotherOrder_Then_EntryPointsThatUseTheMembersThatMovedShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Low, High, Normal }", now: "Low, Normal, High }");

        result.GetAffected().Should().Equal("Priority.Normal", "Priority.High");
        result.GetImpacted().Should().Equal("Tests.UsesHigh", "Tests.UsesNormal");
    }

    [Test]
    [Arguments("NotFound = 404,")]
    [Arguments("NotFound,")]
    public void Analyze_When_ValueOfEnumMemberChanged_Then_EntryPointsThatUseTheMembersThatCountOnFromItShouldBeImpacted(string was)
    {
        var result = TestCodeBase.Analyze(Source, was, now: "NotFound = 100,");

        // Fatal has a value of its own, and Unknown counts on from that one.
        result.GetAffected().Should().Equal("ErrorCode.NotFound", "ErrorCode.Invalid", "ErrorCode.Timeout");
        result.GetImpacted().Should().Equal("Tests.UsesInvalid", "Tests.UsesNotFound", "Tests.UsesTimeout");
    }

    [Test]
    public void Analyze_When_ConstantThatAnEnumMemberIsComputedFromChanged_Then_EntryPointsThatUseTheMembersThatCountOnFromItShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "FirstSize = 9;", now: "FirstSize = 10;");

        result.GetAffected().Should().Equal("Limits.FirstSize");
        result.GetImpacted().Should().Equal("Tests.UsesLarge", "Tests.UsesSmall");
        result.GetPath("Tests.UsesLarge").Should().Equal("Tests.UsesLarge()", "Size.Large", "Size.Small", "Limits.FirstSize");
    }

    [Test]
    public void Analyze_When_EnumMemberWasAddedAndTheMembersAfterItHaveValuesOfTheirOwn_Then_OnlyEntryPointsThatUseTheAddedMemberShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Source, was: "Read = 1, Execute = 4 }", now: "Read = 1, Write = 2, Execute = 4 }");

        result.GetAffected().Should().Equal("Access.Write");
        result.GetImpacted().Should().Equal("Tests.UsesWrite");
    }

    [Test]
    public void Analyze_When_EnumIsUsedWithoutNamingAMember_Then_OnlyTheAssembliesShouldTakeItToUseEachMember()
    {
        const string source = """
            public enum Priority { Low, Normal, High }

            public class Tests
            {
                [EntryPoint]
                public void UsesAllValues() { var values = Enum.GetValues<Priority>(); }

                [EntryPoint]
                public void ConvertsNumber() { var priority = (Priority)1; }

                [EntryPoint]
                public void UsesNoEnum() { }
            }
            """;

        // An enum is also used by its numbers and by all of its values, so an assembly has the members of an enum as part of the enum: what uses the enum uses each of them.
        // The compiler says that these entry points name no member, so from the compilations a member that was added impacts none of them.
        var result = TestCodeBase.Analyze(source, was: "Low, High }", now: "Low, Normal, High }", new FromAssemblies("Tests.ConvertsNumber", "Tests.UsesAllValues"));

        result.GetImpacted().Should().BeEmpty();
    }

    [Test]
    [Arguments("Low, High }")]
    [Arguments("Low, Lowest, Normal, High }")]
    public void Analyze_When_EnumMemberOfReferencedProjectWasAddedOrRemoved_Then_EntryPointsThatUseTheMembersAfterItByNameAloneShouldBeImpacted(string was)
    {
        const string priority = "namespace Shop; public enum Priority { Low, Normal, High }";
        const string tests = """
            using static Shop.Priority;

            public class PriorityTests
            {
                [EntryPoint]
                public void UsesImportedLow() { var value = (int)Low; }

                [EntryPoint]
                public void UsesImportedHigh() { var value = (int)High; }

                [EntryPoint]
                public void UsesQualifiedHigh() { var value = (int)Shop.Priority.High; }
            }
            """;
        var testee = new TestCodeBase()
            .AddProject("Shop", ("Priority.cs", priority))
            .AddProject("Shop.Tests", ["Shop"], ("PriorityTests.cs", tests));

        var result = testee.Analyze(testee.Modified("Shop", "Priority.cs", was, now: "Low, Normal, High }"));

        result.GetImpacted().Should().Equal("PriorityTests.UsesImportedHigh", "PriorityTests.UsesQualifiedHigh");
    }
}
