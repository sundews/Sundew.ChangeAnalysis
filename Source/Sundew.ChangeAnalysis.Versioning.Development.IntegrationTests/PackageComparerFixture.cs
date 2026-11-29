// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageComparerFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using AwesomeAssertions;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Tests the comparison of two versions of a package: the rules for frameworks, assemblies, dependencies and other files (MA01, MA02, MA04, MI01, MI02, MI03, PA07, PA08),
/// and the API of each framework as the code that targets it sees it.
/// </summary>
public class PackageComparerFixture
{
    private const string Order = "namespace Shop; public class Order { public void Send() { } public void Cancel() { } }";
    private const string OrderWithoutCancel = "namespace Shop; public class Order { public void Send() { } }";
    private const string Amount = "namespace Money; public class Amount { }";
    private const string AmountWithCents = "namespace Money; public class Amount { public int Cents => 0; }";
    private const string OrderWithTotal = "namespace Shop; public class Order { public Money.Amount Total() => new Money.Amount(); }";
    private const string OrderWithPrivateTotal = "namespace Shop; public class Order { private Money.Amount Total() => new Money.Amount(); }";
    private static readonly string[] Frameworks = ["net10.0", "netstandard2.0"];

    [Test]
    public void Compare_When_PackagesAreTheSame_Then_ThereShouldBeNoFinding()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly(Frameworks, Order).WithFile("README.md", "Shop");
        var after = new SamplePackage("Shop", "1.0.1").WithAssembly(Frameworks, Order).WithFile("README.md", "Shop");

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().BeEmpty();
        result.Level.Should().Be(ChangeLevel.None);
        result.DeclaredLevel.Should().Be(ChangeLevel.Patch);
        result.Notes.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_MemberIsRemovedForEveryFramework_Then_OneFindingShouldNameEveryFramework()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly(Frameworks, Order);
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly(Frameworks, OrderWithoutCancel);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MA18 M:Shop.Order.Cancel net10.0,netstandard2.0");
        result.Findings[0].Assembly.Should().Be("Shop.dll");
        result.Findings[0].Message.Should().Contain("Cancel");
        result.Level.Should().Be(ChangeLevel.Major);
        result.DeclaredLevel.Should().Be(ChangeLevel.Major);
    }

    [Test]
    public void Compare_When_MemberIsRemovedForOneFramework_Then_FindingShouldNameThatFramework()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly(Frameworks, Order);
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithoutCancel).WithAssembly("netstandard2.0", Order);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MA18 M:Shop.Order.Cancel net10.0");
    }

    [Test]
    public void Compare_When_FrameworkIsDropped_Then_FrameworkShouldBeDropped()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly(["net8.0", "net10.0"], Order);
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", Order);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MA01 net8.0");
    }

    [Test]
    public void Compare_When_FrameworkIsReplacedByACompatibleOne_Then_ApiShouldBeComparedWithTheOneThatReplacedIt()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithAssembly("netstandard2.0", OrderWithoutCancel);
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("netstandard2.0", OrderWithoutCancel);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MA18 M:Shop.Order.Cancel net10.0");
    }

    [Test]
    public void Compare_When_FrameworkIsAdded_Then_FrameworkShouldBeAdded()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("netstandard2.0", Order);
        var after = new SamplePackage("Shop", "1.1.0").WithAssembly(Frameworks, Order);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MI01 net10.0");
        result.Level.Should().Be(ChangeLevel.Minor);
    }

    [Test]
    public void Compare_When_AssemblyIsRemoved_Then_AssemblyShouldBeRemoved()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithAssembly("net10.0", Amount, "Shop.Extras");
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", Order);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MA02 Shop.Extras.dll net10.0");
    }

    [Test]
    public void Compare_When_AssemblyIsAdded_Then_ItShouldCountAsTheTypesItAdds()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order);
        var after = new SamplePackage("Shop", "1.1.0").WithAssembly("net10.0", Order).WithAssembly("net10.0", Amount, "Shop.Extras");

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MI03 Shop.Extras.dll net10.0");
    }

    [Test]
    [Arguments("1.0.0", null, "1.2.0", null, "PA08")]
    [Arguments("1.0.0", null, "2.0.0", null, "MI02")]
    [Arguments("2.0.0", null, "1.0.0", null, "MI02")]
    [Arguments("[1.0.0, 2.0.0)", null, "[1.0.0, 3.0.0)", null, "MI02")]
    [Arguments("1.0.0", "Compile", "2.0.0", "Build,Analyzers,Compile", "PA08")]
    [Arguments("1.0.0", null, "1.0.0", "Compile", "MI02")]
    [Arguments("1.0.0", "Compile", "1.0.0", null, "MI02")]
    public void Compare_When_DependencyChanges_Then_RuleShouldFollowFromHowItChanged(string baseVersions, string? baseExclude, string versions, string? exclude, string expectedRule)
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithDependency("net10.0", "Money", baseVersions, baseExclude);
        var after = new SamplePackage("Shop", "1.1.0").WithAssembly("net10.0", Order).WithDependency("net10.0", "Money", versions, exclude);

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal($"{expectedRule} Money net10.0");
    }

    [Test]
    [Arguments(null, "MI02")]
    [Arguments("Compile", "PA08")]
    public void Compare_When_DependencyIsAddedOrRemoved_Then_ItShouldBeMinorUnlessOnlyTheBuildUsesIt(string? exclude, string expectedRule)
    {
        var without = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithDependency("net10.0", "Other", "1.0.0");
        var with = new SamplePackage("Shop", "1.1.0").WithAssembly("net10.0", Order).WithDependency("net10.0", "Other", "1.0.0").WithDependency("net10.0", "Money", "1.0.0", exclude);

        var added = TestPackages.Compare(without, with);
        var removed = TestPackages.Compare(with, without);

        TestPackages.Format(added).Should().Equal($"{expectedRule} Money net10.0");
        added.Findings[0].Message.Should().EndWith("was added.");
        TestPackages.Format(removed).Should().Equal($"{expectedRule} Money net10.0");
        removed.Findings[0].Message.Should().EndWith("was removed.");
    }

    [Test]
    public void Compare_When_FrameworkReferenceIsAdded_Then_DependencyShouldBeAdded()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order);
        var after = new SamplePackage("Shop", "1.1.0").WithAssembly("net10.0", Order).WithFrameworkReference("net10.0", "Microsoft.AspNetCore.App");

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MI02 Microsoft.AspNetCore.App net10.0");
        result.Findings[0].Message.Should().Be("The framework reference 'Microsoft.AspNetCore.App' was added.");
    }

    [Test]
    [Arguments(false, false, "MA04", "The dependency on Money was raised from 1.0.0 to 2.0.0, a new major version, and its types are in the public API.", "are not both found")]
    [Arguments(true, true, "MA04", "The dependency on Money was raised from 1.0.0 to 2.0.0, a new major version whose public API has major changes, and its types are in the public API.", null)]
    [Arguments(true, false, "MI02", "The dependency on Money was raised from 1.0.0 to 2.0.0, a new major version whose public API has no change that the comparison sees, and its types are in the public API.", "a consumer that also uses Money gets that version")]
    public void Compare_When_DependencyWhoseTypesAreInTheApiIsRaisedToANewMajorVersion_Then_ItShouldBeMajorOnlyWhenItsOwnApiHasMajorChanges(bool isDependencyFound, bool isDependencyApiBroken, string expectedRule, string expectedMessage, string? expectedNote)
    {
        var money1 = new SamplePackage("Money", "1.0.0").WithAssembly("net10.0", AmountWithCents);
        var money2 = new SamplePackage("Money", "2.0.0").WithAssembly("net10.0", isDependencyApiBroken ? Amount : AmountWithCents);
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money1.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "1.0.0");
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money2.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "2.0.0");
        using var directory = new TemporaryDirectory();
        var options = isDependencyFound
            ? new PackageComparisonOptions { BaseDependencySources = [new PackageSet([TestPackages.Read(money1, directory)])], DependencySources = [new PackageSet([TestPackages.Read(money2, directory)])] }
            : PackageComparisonOptions.Default;

        var result = TestPackages.Compare(before, after, options);

        // A dependency that is not found is taken to have one assembly of its name, and its versions cannot be compared.
        TestPackages.Format(result).Should().Equal($"{expectedRule} Money net10.0");
        result.Findings[0].Message.Should().Be(expectedMessage);
        if (expectedNote == null)
        {
            result.Notes.Should().BeEmpty();
        }
        else
        {
            result.Notes.Should().ContainSingle().Which.Should().Contain(expectedNote);
        }
    }

    [Test]
    public void Compare_When_DependencyWhoseTypesAreNotInTheApiIsRaisedToANewMajorVersion_Then_ItShouldBeMinor()
    {
        var money1 = new SamplePackage("Money", "1.0.0").WithAssembly("net10.0", Amount);
        var money2 = new SamplePackage("Money", "2.0.0").WithAssembly("net10.0", Amount);
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", OrderWithPrivateTotal, references: [money1.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "1.0.0");
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithPrivateTotal, references: [money2.GetAssembly("net10.0")]).WithDependency("net10.0", "Money", "2.0.0");

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("MI02 Money net10.0");
        result.Notes.Should().Equal("The dependency on Money was raised to a new major version, 2.0.0, which is a minor change of this package: a consumer that also uses Money gets that version, and code of it that was written for 1.0.0 may break.");
    }

    [Test]
    public void Compare_When_DependencyHasAnAssemblyOfAnotherName_Then_ItsAssembliesShouldTellWhetherItsTypesAreInTheApi()
    {
        var money1 = new SamplePackage("Money", "1.0.0").WithAssembly("net10.0", AmountWithCents, "Money.Core");
        var money2 = new SamplePackage("Money", "2.0.0").WithAssembly("net10.0", Amount, "Money.Core");
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money1.GetAssembly("net10.0", "Money.Core")]).WithDependency("net10.0", "Money", "1.0.0");
        var after = new SamplePackage("Shop", "2.0.0").WithAssembly("net10.0", OrderWithTotal, references: [money2.GetAssembly("net10.0", "Money.Core")]).WithDependency("net10.0", "Money", "2.0.0");
        using var directory = new TemporaryDirectory();
        var options = new PackageComparisonOptions { BaseDependencySources = [new PackageSet([TestPackages.Read(money1, directory)])], DependencySources = [new PackageSet([TestPackages.Read(money2, directory)])] };

        var found = TestPackages.Compare(before, after, options);
        var notFound = TestPackages.Compare(before, after);

        TestPackages.Format(found).Should().Equal("MA04 Money net10.0");
        TestPackages.Format(notFound).Should().Equal("MI02 Money net10.0");
    }

    [Test]
    public void Compare_When_FilesOrMetadataChange_Then_ItShouldBeAPatchChangeAndTheCommitShouldNotCount()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order).WithFile("README.md", "Shop").WithFile("lib/net10.0/Shop.pdb", "1").WithMetadata("<description>A shop.</description>");
        var after = new SamplePackage("Shop", "1.0.1").WithAssembly("net10.0", Order).WithFile("README.md", "The shop").WithFile("docs/guide.md", "Guide").WithFile("lib/net10.0/Shop.pdb", "2").WithMetadata("<description>The shop.</description>");

        var result = TestPackages.Compare(before, after);

        TestPackages.Format(result).Should().Equal("PA07 README.md", "PA07 docs/guide.md", "PA07 description");
        result.Level.Should().Be(ChangeLevel.Patch);
        result.BasePackage.RepositoryCommit.Should().Be("1111111111");
        result.Package.RepositoryCommit.Should().Be("2222222222");
    }

    [Test]
    public void Compare_When_PackageHasMoreThanItsApi_Then_OtherContractsShouldSaySo()
    {
        var before = new SamplePackage("Shop", "1.0.0").WithAssembly("net10.0", Order);
        var after = new SamplePackage("Shop", "1.0.1").WithAssembly("net10.0", Order)
            .WithMetadata("<packageTypes><packageType name=\"DotnetTool\" /></packageTypes>")
            .WithFile("build/Shop.targets", "<Project />")
            .WithFile("analyzers/dotnet/cs/Shop.Generator.dll", "generator");

        var result = TestPackages.Compare(before, after);

        result.OtherContracts.Should().Be(OtherContracts.CommandLine | OtherContracts.MSBuild | OtherContracts.Analyzers);
        TestPackages.Format(result).Should().Equal("PA07 analyzers/dotnet/cs/Shop.Generator.dll", "PA07 build/Shop.targets", "PA07 packageTypes");
    }

    [Test]
    public void Compare_When_VersionIsBelowOne_Then_RequiredLevelShouldBeShiftedUnlessStrict()
    {
        var before = new SamplePackage("Shop", "0.1.0").WithAssembly("net10.0", Order);
        var after = new SamplePackage("Shop", "0.2.0").WithAssembly("net10.0", OrderWithoutCancel);

        var result = TestPackages.Compare(before, after);

        result.Level.Should().Be(ChangeLevel.Major);
        result.DeclaredLevel.Should().Be(ChangeLevel.Minor);
        result.GetRequiredLevel().Should().Be(ChangeLevel.Minor);
        result.GetRequiredLevel(VersionsBelowOne.Strict).Should().Be(ChangeLevel.Major);
    }
}
