// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiComparerFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;

/// <summary>
/// Tests what the comparison of the public API of two assemblies gives besides the rules of its findings.
/// </summary>
public class ApiComparerFixture
{
    private const string Order = "public class Order { public void Send() { } public void Cancel() { } }";

    [Test]
    [Arguments(Order, ChangeLevel.None)]
    [Arguments("[DebuggerDisplay(\"Order\")] public class Order { public void Send() { } public void Cancel() { } }", ChangeLevel.Patch)]
    [Arguments("public class Order { public void Send() { } public void Cancel() { } public void Ship() { } }", ChangeLevel.Minor)]
    [Arguments("public class Order { public void Send() { } public void Ship() { } }", ChangeLevel.Major)]
    public void Compare_Then_LevelShouldBeTheHighestLevelOfTheFindings(string source, ChangeLevel expectedLevel)
    {
        var result = ApiComparer.Compare(TestApi.Compile(Order).Assembly, TestApi.Compile(source).Assembly);

        result.Level.Should().Be(expectedLevel);
    }

    [Test]
    public void Compare_Then_FindingShouldSayItsRuleItsSymbolAndWhatDiffers()
    {
        var result = ApiComparer.Compare(TestApi.Compile(Order).Assembly, TestApi.Compile("public class Order { public void Send() { } }").Assembly);

        var finding = result.Findings.Should().ContainSingle().Which;
        finding.Rule.Should().Be(VersioningRules.MemberRemoved);
        finding.Level.Should().Be(ChangeLevel.Major);
        finding.SymbolId.Should().Be("M:Order.Cancel");
        finding.Message.Should().Be("The method 'Order.Cancel()' was removed.");
        finding.Difference.Should().BeOfType<ApiDifference.MemberRemoved>().Which.Member.Name.Should().Be("Cancel");
    }

    [Test]
    public void Compare_Then_FindingsShouldBeInTheOrderOfTheIdsOfTheTypesAndOfTheirMembers()
    {
        const string source = "public class Line { public int Count; public void Add() { } } public class Order { public void Send() { } } public class Batch { public void Run() { } }";
        const string changedSource = "public class Line { public long Count; public int Add() => 0; } public class Order { public int Send() => 0; } public class Batch { public int Run() => 0; }";

        var result = TestApi.Compare(new ApiCase("Order", source, changedSource));

        result.FromSources.Should().Equal("MA32 M:Batch.Run", "MA32 F:Line.Count", "MA32 M:Line.Add", "MA32 M:Order.Send");
        result.FromAssemblies.Should().Equal(result.FromSources);
    }

    [Test]
    public void Compare_When_AttributeIsNamedAsExhaustive_Then_AddedCaseShouldBeAMajorChange()
    {
        var apiCase = new ApiCase(
            "Exhaustive",
            "public sealed class ExhaustiveAttribute : Attribute; [Exhaustive] public enum Level { Low, High }",
            "public sealed class ExhaustiveAttribute : Attribute; [Exhaustive] public enum Level { Low, High, Higher }");

        var result = TestApi.Compare(apiCase, new ApiComparisonOptions { ExhaustiveAttributes = new[] { "ExhaustiveAttribute" } });
        var defaultResult = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal("MA17 T:Level");
        result.FromAssemblies.Should().Equal(result.FromSources);
        defaultResult.FromSources.Should().Equal("MI10 F:Level.Higher");
    }

    [Test]
    public void Compare_When_AssemblyWasReadWithoutItsInternalMembers_Then_MemberThatBecameInternalShouldCountAsRemoved()
    {
        var baseAssembly = TestApi.Emit(TestApi.Compile(Order));
        var assembly = TestApi.Emit(TestApi.Compile("public class Order { public void Send() { } internal void Cancel() { } }"));

        var result = TestApi.Format(ApiComparer.Compare(TestApi.Load(baseAssembly, MetadataImportOptions.Public), TestApi.Load(assembly, MetadataImportOptions.Public)));
        var resultOfAllMembers = TestApi.Format(ApiComparer.Compare(TestApi.Load(baseAssembly), TestApi.Load(assembly)));

        result.Should().Equal("MA18 M:Order.Cancel");
        resultOfAllMembers.Should().Equal("MA19 M:Order.Cancel");
    }

    [Test]
    public void Compare_When_DifferenceIsInExperimentalApi_Then_DifferenceShouldSayThatItIsExperimental()
    {
        var baseCompilation = TestApi.Compile("public class Order { [Experimental(\"SHOP001\")] public void Send() { } public void Cancel() { } }");
        var compilation = TestApi.Compile("public class Order { }");

        var result = ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly);

        result.Findings.Select(x => (x.Rule.Id, x.SymbolId, x.Difference.IsExperimental)).Should().Equal(("MA18", "M:Order.Cancel", false), ("MI18", "M:Order.Send", true));
    }

    [Test]
    public void Compare_When_CancellationIsRequested_Then_OperationCanceledExceptionShouldBeThrown()
    {
        var assembly = TestApi.Compile(Order).Assembly;
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        var act = () => ApiComparer.Compare(assembly, assembly, null, cancellationTokenSource.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    [Test]
    public void Compare_When_AssembliesAreSourcesAndAnAssembly_Then_TheyShouldCompareAsTwoOfAKind()
    {
        var baseCompilation = TestApi.Compile(Order);
        var compilation = TestApi.Compile("public class Order { public void Send() { } }");

        var result = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), compilation.Assembly));
        var reverseResult = TestApi.Format(ApiComparer.Compare(compilation.Assembly, TestApi.Load(TestApi.Emit(baseCompilation))));

        result.Should().Equal("MA18 M:Order.Cancel");
        reverseResult.Should().Equal("MI09 M:Order.Cancel");
    }
}
