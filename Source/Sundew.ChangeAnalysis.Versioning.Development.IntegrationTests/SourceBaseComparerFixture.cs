// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceBaseComparerFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using NuGet.Versioning;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// Tests comparing a package with its sources as they were at the base: the sources are compiled again from what the debug information of the build records, once with the changes undone.
/// </summary>
public class SourceBaseComparerFixture
{
    private const string OrderPath = "Shop/Order.cs";
    private const string InvoicePath = "Shop/Invoice.cs";
    private const string Order = "namespace Shop;\n\npublic class Order\n{\n    public void Send() { }\n\n    public void Cancel() { }\n}\n";
    private const string Invoice = "namespace Shop;\n\npublic class Invoice { }\n";

    // The sample packages are compiled against every assembly that the tests run with, some of which are only in the directory of the tests.
    private static readonly string[] TestDirectories = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(x => Path.GetDirectoryName(x)!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    [Test]
    public void Compare_When_APublicMethodWasRemoved_Then_FindingShouldBeMajorAgainstTheVersionOfTheBase()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("    public void Cancel() { }\n", string.Empty), "1.0.1");

        var result = SourceBaseComparer.Compare(package, new ChangeSet(change), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories, BaseVersion = new NuGetVersion(1, 0, 0), BaseCommit = "abc" });

        result.Findings.Select(x => $"{x.Rule.Id} {x.Subject} {x.Assembly} {string.Join(",", x.Frameworks)}").Should().Equal("MA18 M:Shop.Order.Cancel Shop.dll net10.0");
        result.Level.Should().Be(ChangeLevel.Major);
        result.IsSourceBase.Should().BeTrue();
        result.IsBaseVersionKnown.Should().BeTrue();
        result.BasePackage.Version.Should().Be(new NuGetVersion(1, 0, 0));
        result.BasePackage.RepositoryCommit.Should().Be("abc");
        result.Notes.Should().BeEmpty();
    }

    [Test]
    [Arguments(true, "MA", "T:Shop.Invoice")]
    [Arguments(false, "MI", "T:Shop.Invoice")]
    public void Compare_When_AFileWasDeletedOrAdded_Then_ItsTypeShouldBeRemovedOrAdded(bool isDeleted, string expectedRulePrefix, string expectedSubject)
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var invoicePath = repository.GetPath(InvoicePath);
        if (!isDeleted)
        {
            repository.Write(InvoicePath, Invoice);
        }

        var package = repository.Build("1.0.1");
        FileChange change = isDeleted ? new DeletedFile(invoicePath, Invoice) : new AddedFile(invoicePath, Invoice);

        var result = SourceBaseComparer.Compare(package, new ChangeSet(change), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        var finding = result.Findings.Should().ContainSingle().Subject;
        finding.Rule.Id.Should().StartWith(expectedRulePrefix);
        finding.Subject.Should().Be(expectedSubject);
        result.IsBaseVersionKnown.Should().BeFalse();
    }

    [Test]
    public void Compare_When_NoSourceOfTheAssemblyChanged_Then_ItShouldNotBeCompiled()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.1", (OrderPath, Order));
        var readmePath = repository.Write("README.md", "Shop");

        // Without the directories of the tests, a compilation would say that assemblies it was compiled against are not found.
        var result = SourceBaseComparer.Compare(package, new ChangeSet(new ModifiedFile(readmePath, "Old")), new SourceBaseOptions(repository.Root));

        result.Findings.Should().BeEmpty();
        result.Notes.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_AFileIsNamedByMoreThanOneChange_Then_TheBaseShouldHaveTheTextOfItsFirstChange()
    {
        using var repository = new SampleRepository();
        var withoutCancel = Order.Replace("    public void Cancel() { }\n", string.Empty);
        var (_, package) = repository.Change(OrderPath, withoutCancel, withoutCancel.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));
        var path = repository.GetPath(OrderPath);

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new ModifiedFile(path, Order), new ModifiedFile(path, withoutCancel)), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Select(x => $"{x.Rule.Id} {x.Subject}").Should().Equal("MA18 M:Shop.Order.Cancel");
    }

    [Test]
    [Arguments("Shop/Invoice.cs.txt", true)]
    [Arguments("Shop.Tests/Invoice.cs", true)]
    [Arguments("Shop/Bills/Invoice.cs", false)]
    public void Compare_When_AFileWasRenamedIntoTheAssembly_Then_ItsTypeShouldBeNewUnlessTheAssemblyHadIt(string oldPath, bool isNew)
    {
        using var repository = new SampleRepository();
        repository.Write("Shop.Tests/Shop.Tests.csproj", "<Project />");
        repository.Write(OrderPath, Order);
        var invoicePath = repository.Write(InvoicePath, Invoice);
        var package = repository.Build("1.0.1");
        var oldText = oldPath.EndsWith(".cs", StringComparison.Ordinal) ? Invoice : null;

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new RenamedFile(repository.GetPath(oldPath), invoicePath, oldText)), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        if (isNew)
        {
            var finding = result.Findings.Should().ContainSingle().Subject;
            finding.Subject.Should().Be("T:Shop.Invoice");
            finding.Level.Should().Be(ChangeLevel.Minor);
        }
        else
        {
            result.Findings.Should().BeEmpty();
        }
    }

    [Test]
    public void Compare_When_AFileWasDeletedFromADirectoryOutsideOfTheProject_Then_ItsTypeShouldBeRemovedWhenTheAssemblyHasFilesThere()
    {
        using var repository = new SampleRepository();
        var orderPath = repository.Write(OrderPath, Order);
        var commonPath = repository.Write("Shared/Common.cs", "namespace Shop;\n\npublic static class Common { }\n");
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [orderPath, commonPath]));

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new DeletedFile(repository.GetPath("Shared/Gone.cs"), "namespace Shop;\n\npublic class Gone { }\n")), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Select(x => $"{x.Rule.Id} {x.Subject}").Should().ContainSingle().Which.Should().EndWith("T:Shop.Gone");
    }

    [Test]
    public void Compare_When_AFileThatTheAssemblyDoesNotCompileChanged_Then_ItShouldNotBeInTheBase()
    {
        using var repository = new SampleRepository();
        var orderPath = repository.Write(OrderPath, Order);
        var excludedPath = repository.Write("Shop/Excluded.cs", "namespace Shop;\n\npublic class Excluded { public void Run() { } }\n");
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [orderPath]));

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new ModifiedFile(orderPath, Order), new ModifiedFile(excludedPath, "namespace Shop;\n\npublic class Excluded { }\n")), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_TheLastFileOfAFolderThatTheProjectLinksWasDeleted_Then_ItsTypeShouldBeRemoved()
    {
        using var repository = new SampleRepository();
        repository.Write("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <Compile Include=\"..\\Shared\\*.cs\" />\n  </ItemGroup>\n</Project>\n");
        var package = repository.Build("1.0.1", (OrderPath, Order));

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new DeletedFile(repository.GetPath("Shared/Gone.cs"), "namespace Shop;\n\npublic class Gone { }\n")), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Select(x => x.Subject).Should().Equal("T:Shop.Gone");
    }

    [Test]
    public void Compare_When_ANestedProjectWasDeletedWithItsFiles_Then_TheyShouldNotBeRemovedFromTheOuterProject()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.1", (OrderPath, Order));
        var changeSet = new ChangeSet(
            new DeletedFile(repository.GetPath("Shop/Plugins/Plugins.csproj"), null),
            new DeletedFile(repository.GetPath("Shop/Plugins/Plugin.cs"), "namespace Shop.Plugins;\n\npublic class Plugin { }\n"));

        var result = SourceBaseComparer.Compare(package, changeSet, new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_AFileWasRenamedToThePathOfAFileThatWasDeleted_Then_TheDeletedFileShouldStillBeInTheBase()
    {
        using var repository = new SampleRepository();
        const string Other = "namespace Shop;\n\npublic class Other { }\n";
        repository.Write(OrderPath, Order);
        var invoicePath = repository.Write(InvoicePath, Other);
        var package = repository.Build("1.0.1");
        var changeSet = new ChangeSet(new DeletedFile(invoicePath, Invoice), new RenamedFile(repository.GetPath("Shop/Other.cs"), invoicePath, Other));

        var result = SourceBaseComparer.Compare(package, changeSet, new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Select(x => x.Subject).Should().Equal("T:Shop.Invoice");
    }

    [Test]
    public void Compare_When_TheProjectHasAnotherNameThanTheAssembly_Then_ItShouldBeFoundFromTheSourceFiles()
    {
        using var repository = new SampleRepository();
        var orderPath = repository.Write(OrderPath, Order);
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [orderPath], assemblyName: "Shop.Core"));

        var result = SourceBaseComparer.Compare(package, new ChangeSet(new DeletedFile(repository.GetPath(InvoicePath), Invoice)), new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories });

        result.Findings.Select(x => $"{x.Subject} {x.Assembly}").Should().Equal("T:Shop.Invoice Shop.Core.dll");
    }

    [Test]
    public void Compare_When_TheSourceFilesAreNotInTheRepository_Then_ANoteShouldSaySo()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("    public void Cancel() { }\n", string.Empty), isMapped: true);

        var result = SourceBaseComparer.Compare(package, new ChangeSet(change), new SourceBaseOptions(repository.Root) { SourceRoots = [new SourceRoot("/_/", Path.Combine(Path.GetTempPath(), "elsewhere") + Path.DirectorySeparatorChar)] });

        result.Findings.Should().BeEmpty();
        result.Notes.Should().ContainSingle().Which.Should().StartWith("The source files of Shop.dll for net10.0 are not in the repository as its debug information names them");
    }

    [Test]
    public void Compare_When_AProjectOrBuildFileChanged_Then_ANoteShouldSayThatTheCurrentBuildIsUsed()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("    public void Cancel() { }\n", string.Empty));
        var projectPath = repository.GetPath("Shop/Shop.csproj");
        var changeSet = new ChangeSet(change, new ModifiedFile(projectPath, "<Project />"));
        var sourceChanges = SourceComparer.Compare(changeSet, [package], repository.Options).GetPackage("Shop");

        var result = SourceBaseComparer.Compare(package, changeSet, new SourceBaseOptions(repository.Root) { ReferenceDirectories = TestDirectories }, sourceChanges);

        result.Notes.Should().ContainSingle().Which.Should().StartWith("A project or build file of Shop.dll changed, and both versions of its sources are compiled with the options, the files and the references of the current build:");
    }

    [Test]
    public void Compile_When_AnAssemblyThatItWasCompiledAgainstIsNotFound_Then_ANoteShouldSaySo()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.1", (OrderPath, Order));
        var inputs = package.DebugInformation.Single().CompilationInputs.Map([SourceRoot.ForRepository(repository.Root)]);

        var result = SourceBaseComparer.Compile("Shop", inputs, new ChangeSet(new ModifiedFile(repository.GetPath(OrderPath), null)), new ReferenceResolver([]));

        result.Notes.Should().HaveCount(2);
        result.Notes[0].Should().Be($"The text of {repository.GetPath(OrderPath)} before the change is not known, so the sources at the base are compiled with its text as it is.");
        result.Notes[1].Should().StartWith($"{inputs.References.Length} assemblies that it was compiled against are not found, so a type of them is compared by its name: ");
        result.Base.SyntaxTrees.Should().ContainSingle();
        result.Current.SyntaxTrees.Should().ContainSingle();
    }

    [Test]
    public void Compile_When_TheAssembliesItWasCompiledAgainstAreFound_Then_TheCurrentSourcesShouldHaveTheApiOfTheBuiltAssembly()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.1", (OrderPath, Order), (InvoicePath, Invoice));
        var inputs = package.DebugInformation.Single().CompilationInputs.Map([SourceRoot.ForRepository(repository.Root)]);

        var result = SourceBaseComparer.Compile("Shop", inputs, new ChangeSet(), ReferenceResolver.ForProject(repository.GetPath("Shop/Shop.csproj"), TestDirectories));

        result.Notes.Should().BeEmpty();
        result.Current.GetDiagnostics().Where(x => x.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
        var built = TestApi.Load(package.Frameworks.Single().Assemblies.Single().Image.ToArray(), Microsoft.CodeAnalysis.MetadataImportOptions.Public);
        ApiComparer.Compare(built, result.Current.Assembly).Findings.Should().BeEmpty();
    }
}
