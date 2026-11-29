// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSourceFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.Base;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests the analysis of the changes that a change source provides, which is how the analysis is independent of where the changes come from.
/// </summary>
public class ChangeSourceFixture
{
    private const string Source = """
        public class Calculator
        {
            public int Add(int left, int right)
            {
                return left + right;
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void Adds()
            {
                new Calculator().Add(1, 2);
            }
        }
        """;

    [Test]
    public async Task AnalyzeAsync_When_ChangeSourceProvidesChanges_Then_TheyShouldBeAnalyzed()
    {
        var codeBase = TestCodeBase.Create(Source);
        var changeSource = new ChangeSource(R.Success(new ChangeSet(codeBase.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "right + left", now: "left + right"))));
        var testee = new ImpactAnalyzer(new TestEntryPointProvider());

        var result = await testee.AnalyzeAsync(changeSource, codeBase.CodeBase);

        result.IsSuccess.Should().BeTrue();
        result.Value!.GetImpacted().Should().Equal("Tests.Adds");
    }

    [Test]
    public async Task AnalyzeAsync_When_ChangeSourceFails_Then_ResultShouldBeItsError()
    {
        var error = new ChangeSourceUnavailable("The source control system does not answer.");
        var testee = new ImpactAnalyzer(new TestEntryPointProvider());

        var result = await testee.AnalyzeAsync(new ChangeSource(R.Error<ChangeSourceError>(error)), TestCodeBase.Create(Source).CodeBase);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeSameAs(error);
    }

    [Test]
    public void Merge_Then_ResultShouldHaveTheChangesOfBothChangeSets()
    {
        var first = new ModifiedFile("First.cs", "old");
        var second = new AddedFile("Second.cs");
        var testee = new ChangeSet(first);

        var result = testee.Merge(new ChangeSet(second));

        result.Should().Be(new ChangeSet(first, second));
        ChangeSet.Empty.Merge(ChangeSet.Empty).Should().Be(ChangeSet.Empty);
    }

    private sealed record ChangeSourceUnavailable(string Message) : ChangeSourceError(Message);

    private sealed class ChangeSource : IChangeSource
    {
        private readonly R<ChangeSet, ChangeSourceError> changes;

        public ChangeSource(R<ChangeSet, ChangeSourceError> changes)
        {
            this.changes = changes;
        }

        public ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default)
        {
            return this.changes.ToValueTask();
        }
    }
}
