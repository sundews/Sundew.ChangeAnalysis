// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSetFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Development.IntegrationTests;

using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests the set of changes that an analysis starts from.
/// </summary>
public class ChangeSetFixture
{
    [Test]
    public void Constructor_When_NoBasesAreGiven_Then_BasesShouldBeEmpty()
    {
        var testee = new ChangeSet(new AddedFile("First.cs"));

        testee.Bases.Should().BeEmpty();
        ChangeSet.Empty.Bases.Should().BeEmpty();
    }

    [Test]
    public void Merge_Then_ResultShouldHaveTheChangesAndTheBasesOfBothChangeSets()
    {
        var first = new ModifiedFile("First.cs", "old");
        var second = new AddedFile("Second.cs");
        var release = new ChangeBase("4f2a91c", "v.17.0.0");
        var branch = new ChangeBase("9d03b7e", "origin/main");
        var testee = new ChangeSet(new FileChange[] { first }, new[] { release });

        var result = testee.Merge(new ChangeSet(new FileChange[] { second }, new[] { branch }));

        result.FileChanges.Should().Equal(first, second);
        result.Bases.Should().Equal(release, branch);
        result.Should().Be(new ChangeSet(new FileChange[] { first, second }, new[] { release, branch }));
    }
}
