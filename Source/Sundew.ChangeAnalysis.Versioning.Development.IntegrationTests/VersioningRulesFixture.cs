// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersioningRulesFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests the table of the rules.
/// </summary>
public class VersioningRulesFixture
{
    // The rules that say nothing about the public API of an assembly: the ones for packages, dependencies and target frameworks,
    // and the ones for changes that leave the public API as it is. They are not found by comparing two assemblies.
    private static readonly string[] RulesOutsideOfTheApi = ["MA01", "MA04", "MI01", "MI02", "MI21", "MA51", "PA01", "PA02", "PA04", "PA07", "PA08", "PA09", "PA10", "PA11", "NO01", "NO02", "NO03"];

    // The rules for what identifies an assembly, which have tests of their own.
    private static readonly string[] RulesOfAssemblies = ["MA02", "MA03"];

    [Test]
    public void All_Then_EachRuleShouldBeThereOnceInTheOrderOfItsLevelAndId()
    {
        var ids = VersioningRules.All.Select(x => x.Id).ToList();

        ids.Should().OnlyHaveUniqueItems().And.HaveCount(86);
        ids.Should().Equal(
            Enumerable.Range(1, 51).Select(x => $"MA{x:00}")
                .Concat(Enumerable.Range(1, 21).Select(x => $"MI{x:00}"))
                .Concat(Enumerable.Range(1, 11).Select(x => $"PA{x:00}"))
                .Concat(Enumerable.Range(1, 3).Select(x => $"NO{x:00}")));
    }

    [Test]
    [Arguments("MA", ChangeLevel.Major)]
    [Arguments("MI", ChangeLevel.Minor)]
    [Arguments("PA", ChangeLevel.Patch)]
    [Arguments("NO", ChangeLevel.None)]
    public void All_Then_IdShouldTellTheLevelOfTheRule(string idPrefix, ChangeLevel expectedLevel)
    {
        var rules = VersioningRules.All.Where(x => x.Id.StartsWith(idPrefix, StringComparison.Ordinal)).ToList();

        rules.Should().NotBeEmpty().And.OnlyContain(x => x.Level == expectedLevel);
    }

    [Test]
    public void All_Then_ExactlyTheMajorRulesShouldSayWhatTheyBreak()
    {
        var rulesThatBreak = VersioningRules.All.Where(x => x.Breaks != Breaks.None).ToList();

        rulesThatBreak.Should().Equal(VersioningRules.All.Where(x => x.Level == ChangeLevel.Major));
        VersioningRules.All.Should().OnlyContain(x => x.Title.Length > 0 && x.Title.EndsWith('.'));
    }

    [Test]
    public void ApiCases_Then_EachRuleForThePublicApiShouldHaveACase()
    {
        var rulesOfCases = ApiCases.All.SelectMany(x => x.Expected).Select(x => x[..4]).Distinct().Concat(RulesOfAssemblies).Concat(RulesOutsideOfTheApi).Order(StringComparer.Ordinal).ToList();

        // A class that becomes a record has a test of its own, because the members of a record are many.
        rulesOfCases.Append("MI08").Order(StringComparer.Ordinal).Should().Equal(VersioningRules.All.Select(x => x.Id).Order(StringComparer.Ordinal));
    }

    [Test]
    public void ApiCases_Then_NamesShouldBeUnique()
    {
        ApiCases.All.Select(x => x.Name).Should().OnlyHaveUniqueItems();
    }
}
