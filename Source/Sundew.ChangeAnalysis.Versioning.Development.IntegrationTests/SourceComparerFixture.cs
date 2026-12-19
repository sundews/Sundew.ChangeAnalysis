// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceComparerFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// Tests relating the changes of sources to the packages that ship them: a change of a declaration is patch, a change of comments none,
/// and a finding of the public API gets the line of its declaration.
/// </summary>
public class SourceComparerFixture
{
    private const string OrderPath = "Shop/Order.cs";
    private const string Order = """
        namespace Shop;

        public class Order
        {
            public void Send() { }

            public void Cancel() { }
        }
        """;

    [Test]
    public void Compare_When_OnlyACommentChanged_Then_TheFileShouldHaveNoChange()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { } // Sends the order."));

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Level.Should().Be(ChangeLevel.None);
        changes.Changes.Select(Describe).Should().Equal("NO01 | Shop/Order.cs | Only whitespace, comments, or code that the preprocessor symbols of the build leave out changed. | Shop.dll | net10.0 | Shop/Order.cs");
        result.UnshippedFiles.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_ABodyChanged_Then_ChangeShouldBePatchAtTheLineOfItsMethod()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        var sourceChange = result.GetPackage("Shop")!.Changes.Should().ContainSingle().Subject;
        sourceChange.Rule.Should().Be(VersioningRules.BodyChanged);
        sourceChange.Message.Should().Be("The method 'Shop.Order.Send' changed, and the public API shows no difference for it.");
        sourceChange.Subject.Should().Be("Shop.Order.Send");
        sourceChange.Assembly.Should().Be("Shop.dll");
        sourceChange.Frameworks.Should().Equal("net10.0");
        sourceChange.Location.Should().Be(new SourceLocation(OrderPath, 5));
    }

    [Test]
    public void Combine_When_APublicMethodWasRemoved_Then_FindingShouldBeMajorAtItsLineBeforeTheChange()
    {
        using var repository = new SampleRepository();
        var basePackage = repository.Build("1.0.0", (OrderPath, Order));
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("    public void Cancel() { }", string.Empty), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        var finding = result.Findings.Should().ContainSingle().Subject;
        finding.Rule.Id.Should().Be("MA18");
        finding.Location.Should().Be(new SourceLocation(OrderPath, 7, true));
        result.Level.Should().Be(ChangeLevel.Major);
    }

    [Test]
    public void Combine_When_ATypeWasAdded_Then_FindingShouldBeAtTheTypeAndItsMembersShouldNotBeChangesOfTheirOwn()
    {
        using var repository = new SampleRepository();
        const string InvoicePath = "Shop/Invoice.cs";
        var basePackage = repository.Build("1.0.0", (OrderPath, Order));
        repository.Write(InvoicePath, "namespace Shop;\n\npublic class Invoice\n{\n    public int Total { get; set; }\n\n    private void Print() { }\n}\n");
        var package = repository.Build("1.1.0");
        var change = new AddedFile(repository.GetPath(InvoicePath));

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        var finding = result.Findings.Should().ContainSingle().Subject;
        finding.Rule.Should().Be(VersioningRules.TypeAdded);
        finding.Location.Should().Be(new SourceLocation(InvoicePath, 3));
    }

    [Test]
    public void Combine_When_AnOverloadWasRemoved_Then_FindingShouldBeAtThatOverload()
    {
        using var repository = new SampleRepository();
        const string Overloads = "namespace Shop;\n\npublic class Order\n{\n    public void Send(int count) { }\n\n    public void Send(string name, int count) { }\n}\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Overloads));
        var (change, package) = repository.Change(OrderPath, Overloads, Overloads.Replace("    public void Send(string name, int count) { }\n", string.Empty), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().ContainSingle(x => x.Rule.Id == "MA18").Which.Location.Should().Be(new SourceLocation(OrderPath, 7, true));
    }

    [Test]
    public void Combine_When_MembersOfEveryKindWereRemoved_Then_EachFindingShouldBeAtTheLineOfItsMember()
    {
        using var repository = new SampleRepository();
        const string Members = """
            namespace Shop;

            public class Amount
            {
                public const int Zero = 0;

                public int Cents;

                public Amount(int cents) { }

                static Amount() { }

                public event System.EventHandler? Changed;

                public int Value { get; set; }

                public int this[int index] => index;

                public T Convert<T>() => default!;

                public static Amount operator +(Amount left, Amount right) => left;

                public static implicit operator int(Amount amount) => 0;

                public class Part { }
            }
            """;
        const string Empty = "namespace Shop;\n\npublic class Amount\n{\n    private Amount(string text) { }\n\n    private Amount(bool flag) { }\n}\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Members));
        var (change, package) = repository.Change(OrderPath, Members, Empty, "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Where(x => x.Assembly != null).Should().AllSatisfy(x => x.Location.Should().NotBeNull($"{x.Rule.Id} {x.Subject} should have a location"));
        var lines = result.Findings.Where(x => x.Location is { IsBeforeChange: true }).ToDictionary(x => x.Subject, x => x.Location!.Line);
        lines.Should().Contain(new Dictionary<string, int>
        {
            ["F:Shop.Amount.Zero"] = 5,
            ["F:Shop.Amount.Cents"] = 7,
            ["M:Shop.Amount.#ctor(System.Int32)"] = 9,
            ["E:Shop.Amount.Changed"] = 13,
            ["P:Shop.Amount.Value"] = 15,
            ["P:Shop.Amount.Item(System.Int32)"] = 17,
            ["M:Shop.Amount.Convert``1"] = 19,
            ["M:Shop.Amount.op_Addition(Shop.Amount,Shop.Amount)"] = 21,
            ["M:Shop.Amount.op_Implicit(Shop.Amount)~System.Int32"] = 23,
            ["T:Shop.Amount.Part"] = 25,
        });
    }

    [Test]
    public void Compare_When_AFileIsOutsideTheShippedProjects_Then_ItShouldBeUnshipped()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var testPath = repository.Write("Shop.Tests/OrderFixture.cs", "public class OrderFixture { }");
        repository.Write("Shop.Tests/Shop.Tests.csproj", "<Project />");
        var readmePath = repository.Write("README.md", "Shop");

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(testPath, "public class OrderFixture { int x; }"), new ModifiedFile(readmePath, "Old")), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Should().BeEmpty();
        result.UnshippedFiles.Should().Equal("README.md", "Shop.Tests/OrderFixture.cs");
    }

    [Test]
    public void Compare_When_TheApiIsNotCompared_Then_AChangedBodyShouldSaySo()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options with { ComparesApi = false });

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Message.Should().Be("The method 'Shop.Order.Send' changed, and the public API is not compared, so the change is taken to leave it as it is.");
    }

    [Test]
    [Arguments("Shop", "and the public API is not compared, so the change is taken to leave it as it is.")]
    [Arguments("Billing", "and the public API shows no difference for it.")]
    public void Compare_When_APackageHasNoApiToCompare_Then_OnlyItsChangedBodyShouldSayThatTheApiIsNotCompared(string packageWithoutApi, string expectedEnd)
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options with { PackagesWithoutApi = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { packageWithoutApi } });

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Message.Should().EndWith(expectedEnd);
    }

    [Test]
    [Arguments(true, "NO01")]
    [Arguments(false, "PA07")]
    public void Compare_When_OnlyADocumentationCommentChangedAndTheApiIsCompared_Then_ItShouldBeAPatchWhenTheDocumentationFilesAreNotCompared(bool comparesDocumentationFiles, string expectedRule)
    {
        using var repository = new SampleRepository();
        var documented = Order.Replace("    public void Send() { }", "    /// <summary>Sends the order.</summary>\n    public void Send() { }");
        var (change, package) = repository.Change(OrderPath, documented, documented.Replace("Sends the order.", "Sends the order to the shop."));
        package = package with { DebugInformation = package.DebugInformation.Select(x => x with { HasDocumentationFile = true }).ToValueArray() };

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options with { ComparesDocumentationFiles = comparesDocumentationFiles });

        // A prediction compiles the API, and the documentation file that the build writes is not there to compare, so its change is told by the sources.
        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Id.Should().Be(expectedRule);
    }

    [Test]
    [Arguments(false, true, "PA07")]
    [Arguments(false, false, "NO01")]
    [Arguments(true, true, "NO01")]
    public void Compare_When_OnlyADocumentationCommentChanged_Then_ItShouldBeAPatchOnlyWhenTheApiIsNotComparedAndTheDocumentationFileIsWritten(bool comparesApi, bool hasDocumentationFile, string expectedRule)
    {
        using var repository = new SampleRepository();
        var documented = Order.Replace("    public void Send() { }", "    /// <summary>Sends the order.</summary>\n    public void Send() { }");
        var (change, package) = repository.Change(OrderPath, documented, documented.Replace("Sends the order.", "Sends the order to the shop."));
        package = package with { DebugInformation = package.DebugInformation.Select(x => x with { HasDocumentationFile = hasDocumentationFile }).ToValueArray() };

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options with { ComparesApi = comparesApi });

        // Without the packages of the build, the documentation file that the build writes from the comments is not compared, so its change is told by the sources.
        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Id.Should().Be(expectedRule);
    }

    [Test]
    [Arguments(true, "")]
    [Arguments(false, "PA07 | README.md | The file 'README.md', which the package packs, changed. |  |  | README.md")]
    public void Compare_When_AFileThatThePackagePacksChanged_Then_ItShouldBeAPatchUnlessThePackagesAreCompared(bool comparesPackages, string expected)
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var readmePath = repository.Write("README.md", "# Shop\n\nOrders.\n");

        // The package packs the file with other line endings, as git can check it out.
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [repository.GetPath(OrderPath)]).WithFile("README.md", "# Shop\r\n\r\nOrders.\r\n"));

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(readmePath, null)), [package], repository.Options with { ComparesPackages = comparesPackages });

        // A package that is compared with its release tells the change of the file by its files.
        result.GetPackage("Shop")!.Changes.Select(Describe).Should().Equal(comparesPackages ? [] : [expected]);
        result.UnshippedFiles.Should().BeEmpty();
        result.UnanalyzedFiles.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_AFileHasTheContentOfAPackedFileOfAnotherName_Then_ItShouldNotBeTakenToBePacked()
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var dataPath = repository.Write("Shop/Data/default.json", "{ }");
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [repository.GetPath(OrderPath)]).WithFile("content/sample.json", "{ }"));

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(dataPath, null)), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Select(x => $"{x.Rule.Id} {x.Subject}").Should().Equal("PA11 Shop/Data/default.json");
    }

    [Test]
    public void Compare_When_ADirectoryWithSourcesChangedAsAWhole_Then_ItShouldBeAPatchThatIsNotAnalyzed()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order), ("Shop/External/Money.cs", "namespace Shop; public class Money { }"));

        // A submodule whose commit changed is a change of its directory.
        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(repository.GetPath("Shop/External"), null)), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Select(x => $"{x.Rule.Id} {x.Subject} {x.Assembly}").Should().Equal("PA11 Shop/External Shop.dll");
        result.UnanalyzedFiles.Should().Equal("Shop/External");
        result.UnshippedFiles.Should().BeEmpty();
    }

    [Test]
    [Arguments("Shop/Shop.csproj", "project")]
    [Arguments("Directory.Build.props", "build")]
    public void Compare_When_OnlyCommentsOfAProjectOrBuildFileChanged_Then_ItShouldBeNoChange(string path, string kind)
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var fullPath = repository.Write(path, "<?xml version=\"1.0\"?>\n<!-- What the project is. -->\n<Project>\n  <PropertyGroup>\n    <!-- Why. -->\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>\n");

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(fullPath, "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>")), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Changes.Select(Describe).Should().Equal($"NO01 | {path} | Only comments or whitespace of the {kind} file changed. | Shop.dll | net10.0 | {path}");
        changes.Notes.Concat(result.Notes).Should().BeEmpty();
    }

    [Test]
    [Arguments("Shop/Shop.csproj", "The project file changed.", "The project file Shop/Shop.csproj of Shop 1.0.0 changed")]
    [Arguments("Directory.Build.props", "A build file that the project is built with changed.", "The build file Directory.Build.props changed, which Shop 1.0.0 is built with")]
    public void Compare_When_AProjectOrBuildFileChanged_Then_ChangeShouldBePatchAndNotAnalyzed(string path, string expectedMessage, string expectedNote)
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var fullPath = repository.Write(path, "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>");

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(fullPath, "<Project />")), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Changes.Select(Describe).Should().Equal($"PA09 | {path} | {expectedMessage} | Shop.dll | net10.0 | {path}");

        // A build file that projects share is told once for the repository, and a project file for its package.
        changes.Notes.Concat(result.Notes).Should().ContainSingle().Which.Should().StartWith(expectedNote);
    }

    [Test]
    [Arguments("NET10_0", "patch")]
    [Arguments("NEVER", "none")]
    public void Compare_When_CodeThatAPreprocessorSymbolDecidesChanged_Then_OnlyTheFrameworksThatCompileItShouldHaveTheChange(string symbol, string expectedLevel)
    {
        using var repository = new SampleRepository();
        var text = $"namespace Shop;\n\npublic class Order\n{{\n#if {symbol}\n    public void Send() {{ }}\n#endif\n}}\n";
        var path = repository.Write(OrderPath, text.Replace("{ }", "{ System.Console.WriteLine(); }"));
        var package = repository.BuildFor("1.0.0", ("net10.0", ["NET10_0"]), ("netstandard2.0", []));

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(path, text)), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Level.ToString().ToLowerInvariant().Should().Be(expectedLevel);
        if (expectedLevel == "patch")
        {
            changes.Changes.Should().ContainSingle().Which.Frameworks.Should().Equal("net10.0");
        }
    }

    [Test]
    public void Compare_When_UsingDirectivesChanged_Then_ChangeShouldBePA10()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, "using System;\n\n" + Order, "using System.Linq;\n\n" + Order);

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Should().Be(VersioningRules.ResourcesOrUsingsChanged);
    }

    [Test]
    public void Compare_When_FilesOfTheProjectAreNotCSharp_Then_ResourcesShouldBePatchAndOtherFilesPatchesThatAreNotAnalyzed()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var resourcesPath = repository.Write("Shop/Texts.resx", "<root />");
        var dataPath = repository.Write("Shop/Data/prices.json", "{}");

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(resourcesPath, "<root/>"), new AddedFile(dataPath)), [package], repository.Options);

        // What another file of the project changes is not known: the build may read it or copy it to the output.
        result.GetPackage("Shop")!.Changes.Select(x => (x.Rule, x.Subject)).Should().Equal((VersioningRules.UnanalyzedFileChanged, "Shop/Data/prices.json"), (VersioningRules.ResourcesOrUsingsChanged, "Shop/Texts.resx"));
        result.UnanalyzedFiles.Should().Equal("Shop/Data/prices.json");
    }

    [Test]
    public void Compare_When_AssemblyHasNoDebugInformation_Then_TheFilesInTheDirectoryOfItsProjectShouldBeItsSources()
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"), symbols: SampleSymbols.None);

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        package.DebugInformation.Should().BeEmpty();
        changes.Changes.Should().ContainSingle().Which.Rule.Should().Be(VersioningRules.BodyChanged);
        changes.Notes.Should().Equal("Shop 1.0.1 has no debug information for Shop.dll, so its source files are taken to be those in the directory of its project, read without the preprocessor symbols of the build.");
    }

    [Test]
    [Arguments(SampleSymbols.SymbolPackage, true)]
    [Arguments(SampleSymbols.SymbolPackage, false)]
    [Arguments(SampleSymbols.Packed, false)]
    [Arguments(SampleSymbols.Embedded, false)]
    public void Compare_When_DebugInformationIsWhereABuildPutsIt_Then_TheChangedFileShouldBeFound(SampleSymbols symbols, bool isMapped)
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"), symbols: symbols, isMapped: isMapped);

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        package.DebugInformation.Should().ContainSingle();
        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Should().Be(VersioningRules.BodyChanged);
    }

    [Test]
    public void Compare_When_TheProjectWasAdded_Then_PackageShouldBeAddedSinceTheBase()
    {
        using var repository = new SampleRepository();
        var path = repository.Write(OrderPath, Order);
        var package = repository.Build("1.0.0");

        var result = SourceComparer.Compare(new ChangeSet(new AddedFile(repository.GetPath("Shop/Shop.csproj")), new AddedFile(path)), [package], repository.Options);

        result.GetPackage("Shop")!.IsAddedSinceBase.Should().BeTrue();
    }

    [Test]
    public void Compare_When_AFileWasDeleted_Then_ItsDeclarationsShouldBeRemovedAtTheirLinesBeforeTheChange()
    {
        using var repository = new SampleRepository();
        const string HelperPath = "Shop/Helper.cs";
        repository.Write(OrderPath, Order);
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new DeletedFile(repository.GetPath(HelperPath), "namespace Shop;\n\ninternal static class Helper\n{\n}\n")), [package], repository.Options);

        var sourceChange = result.GetPackage("Shop")!.Changes.Should().ContainSingle().Subject;
        sourceChange.Rule.Should().Be(VersioningRules.NonPublicChanged);
        sourceChange.Message.Should().Be("The type 'Shop.Helper' was removed, and the public API shows no difference for it.");
        sourceChange.Location.Should().Be(new SourceLocation(HelperPath, 3, true));
    }

    [Test]
    public void Compare_When_AFileWasOnlyRenamed_Then_ItShouldHaveNoChange()
    {
        using var repository = new SampleRepository();
        const string NewPath = "Shop/Orders/Order.cs";
        var path = repository.Write(NewPath, Order);
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new RenamedFile(repository.GetPath(OrderPath), path, Order)), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Should().Be(VersioningRules.FormattingChanged);
    }

    [Test]
    [Arguments(true, "before")]
    [Arguments(false, "after")]
    public void Compare_When_TheTextOfASideOfTheChangeIsNotKnown_Then_ChangeShouldBePatchAndNotAnalyzed(bool isDeleted, string expectedSide)
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var package = repository.Build("1.0.1");
        var path = repository.GetPath("Shop/Helper.cs");
        FileChange change = isDeleted ? new DeletedFile(path, null) : new ModifiedFile(path, "namespace Shop;\n\ninternal static class Helper { }\n");

        var result = SourceComparer.Compare(new ChangeSet(change), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Level.Should().Be(ChangeLevel.Patch);
        var sourceChange = changes.Changes.Should().ContainSingle().Subject;
        sourceChange.Rule.Should().Be(VersioningRules.NonPublicChanged);
        sourceChange.Message.Should().Be($"The file changed, and its text {expectedSide} the change is not known, so its declarations are not compared.");
        changes.Notes.Should().ContainSingle().Which.Should().Be($"The text of Shop/Helper.cs {expectedSide} the change is not known, so what changed in it for Shop 1.0.1 is not analyzed.");
    }

    [Test]
    public void Compare_When_ASourceFileWasRenamedToAFileThatIsNotCompiled_Then_ItsDeclarationsShouldBeRemoved()
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var newPath = repository.Write("Shop/Helper.cs.txt", "namespace Shop;\n\ninternal static class Helper\n{\n}\n");
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new RenamedFile(repository.GetPath("Shop/Helper.cs"), newPath, "namespace Shop;\n\ninternal static class Helper\n{\n}\n")), [package], repository.Options);

        var sourceChange = result.GetPackage("Shop")!.Changes.Should().ContainSingle().Subject;
        sourceChange.Message.Should().Be("The type 'Shop.Helper' was removed, and the public API shows no difference for it.");
        sourceChange.Location.Should().Be(new SourceLocation("Shop/Helper.cs", 3, true));
    }

    [Test]
    [Arguments("Shop.Tests/Helper.cs", "Shop/Helper.cs", "The type 'Shop.Helper' was added, and the public API shows no difference for it.", "Shop/Helper.cs", false)]
    [Arguments("Shop/Helper.cs", "Shop.Tests/Helper.cs", "The type 'Shop.Helper' was removed, and the public API shows no difference for it.", "Shop/Helper.cs", true)]
    public void Compare_When_AFileMovedBetweenAShippedProjectAndAnotherOne_Then_TheShippedProjectShouldGainOrLoseItsDeclarations(string oldPath, string newPath, string expectedMessage, string expectedPath, bool expectedIsBeforeChange)
    {
        using var repository = new SampleRepository();
        const string Helper = "namespace Shop;\n\ninternal static class Helper\n{\n}\n";
        repository.Write(OrderPath, Order);
        repository.Write("Shop.Tests/Shop.Tests.csproj", "<Project />");
        var path = repository.Write(newPath, Helper);
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new RenamedFile(repository.GetPath(oldPath), path, Helper)), [package], repository.Options);

        var sourceChange = result.GetPackage("Shop")!.Changes.Should().ContainSingle().Subject;
        sourceChange.Rule.Should().Be(VersioningRules.NonPublicChanged);
        sourceChange.Message.Should().Be(expectedMessage);
        sourceChange.Location.Should().Be(new SourceLocation(expectedPath, 3, expectedIsBeforeChange));
        result.UnshippedFiles.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_ABuildFileInADirectoryWithoutProjectsChanged_Then_ItShouldBeTakenToBeImportedByTheShippedProjects()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var importedPath = repository.Write("eng/Versions.props", "<Project />");
        repository.Write("tests/Shop.Tests/Shop.Tests.csproj", "<Project />");
        var testsPath = repository.Write("tests/Directory.Build.props", "<Project />");

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(importedPath, "<Project></Project>"), new ModifiedFile(testsPath, "<Project></Project>")), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Select(Describe).Should().Equal("PA09 | eng/Versions.props | A build file that the projects can import changed. | Shop.dll | net10.0 | eng/Versions.props");
        result.Notes.Should().ContainSingle().Which.Should().StartWith("The build file eng/Versions.props changed, which is in the directory of no project, so it is taken to be one that the shipped projects import");
        result.UnshippedFiles.Should().Equal("tests/Directory.Build.props");
    }

    [Test]
    public void Compare_When_AProjectWasAddedToAPackageThatWasThere_Then_PackageShouldNotBeAddedSinceTheBase()
    {
        using var repository = new SampleRepository();
        var orderPath = repository.Write(OrderPath, Order);
        var internalProjectPath = repository.Write("Shop.Internal/Shop.Internal.csproj", "<Project />");
        var internalPath = repository.Write("Shop.Internal/Tax.cs", "namespace Shop;\n\ninternal static class Tax { }\n");
        var package = repository.Read(new SamplePackage("Shop", "1.1.0").WithSources("net10.0", [orderPath]).WithSources("net10.0", [internalPath], assemblyName: "Shop.Internal"));

        var result = SourceComparer.Compare(new ChangeSet(new AddedFile(internalProjectPath), new AddedFile(internalPath)), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.IsAddedSinceBase.Should().BeFalse();
        changes.HasProjectFromBase.Should().BeTrue();

        // The project with the name of the package packs it, so it comes first.
        changes.ProjectFilePaths.Should().Equal(repository.GetPath("Shop/Shop.csproj"), internalProjectPath);
    }

    [Test]
    public void Compare_When_AProjectFileWasRewrittenAndItsSourcesMovedIntoItsDirectory_Then_PackageShouldNotBeAddedSinceTheBase()
    {
        using var repository = new SampleRepository();
        File.Delete(repository.GetPath("Shop/Shop.csproj"));
        var projectPath = repository.Write("Source/Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var orderPath = repository.Write("Source/Shop/Order.cs", Order);
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [orderPath]));

        var result = SourceComparer.Compare(new ChangeSet(new DeletedFile(repository.GetPath("Shop/Shop.csproj"), null), new AddedFile(projectPath), new RenamedFile(repository.GetPath(OrderPath), orderPath, Order)), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.IsAddedSinceBase.Should().BeFalse();
        changes.HasProjectFromBase.Should().BeTrue();
    }

    [Test]
    public void Compare_When_EverySourceOfAProjectThatWasThereWasReplaced_Then_PackageShouldNotBeAddedSinceTheBase()
    {
        using var repository = new SampleRepository();
        var calculatorPath = repository.Write("Shop/Calculator.cs", "namespace Shop;\n\npublic class Calculator { }\n");
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new DeletedFile(repository.GetPath(OrderPath), Order), new AddedFile(calculatorPath)), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.IsAddedSinceBase.Should().BeFalse();
        changes.HasProjectFromBase.Should().BeTrue();
    }

    [Test]
    public void Compare_When_BuildFilesInTheDirectoriesOfProjectsChanged_Then_TheyShouldBelongToThoseProjects()
    {
        using var repository = new SampleRepository();
        var package = repository.Build("1.0.0", (OrderPath, Order));
        var targetsPath = repository.Write("Shop/build/Shop.targets", "<Project />");
        repository.Write("tests/Shop.Tests/Shop.Tests.csproj", "<Project />");
        var testDataPath = repository.Write("tests/Shop.Tests/TestData/Sample.props", "<Project />");
        repository.Write("tests/FSharp/Shop.FSharp.Tests/Shop.FSharp.Tests.fsproj", "<Project />");
        var fsharpPath = repository.Write("tests/FSharp/Directory.Build.props", "<Project />");
        var changeSet = new ChangeSet(
            new ModifiedFile(targetsPath, "<Project></Project>"),
            new ModifiedFile(testDataPath, "<Project></Project>"),
            new ModifiedFile(fsharpPath, "<Project></Project>"),
            new DeletedFile(repository.GetPath("samples/Directory.Build.props"), null),
            new DeletedFile(repository.GetPath("samples/App/App.csproj"), null));

        var result = SourceComparer.Compare(changeSet, [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Should().Match<SourceChange>(x => x.Rule == VersioningRules.UnanalyzedFileChanged && x.Subject == "Shop/build/Shop.targets");
        result.UnanalyzedFiles.Should().Equal("Shop/build/Shop.targets");
        result.UnshippedFiles.Should().Equal("samples/App/App.csproj", "samples/Directory.Build.props", "tests/FSharp/Directory.Build.props", "tests/Shop.Tests/TestData/Sample.props");
        result.Notes.Should().BeEmpty();
    }

    [Test]
    public void Combine_When_AMethodWithAnAliasedParameterChanged_Then_FindingShouldBeAtItsLine()
    {
        using var repository = new SampleRepository();
        const string Saver = "namespace Shop;\n\nusing Amount = System.Int32;\n\npublic class Order\n{\n    public int Save(Amount amount) => amount;\n}\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Saver));
        var (change, package) = repository.Change(OrderPath, Saver, Saver.Replace("public int Save", "[System.Obsolete] public int Save"), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().NotBeEmpty().And.AllSatisfy(x => x.Location.Should().Be(new SourceLocation(OrderPath, 7)));
        result.Findings.Should().NotContain(x => x.Rule == VersioningRules.BodyChanged);
    }

    [Test]
    [Arguments("public class Foo", "PA04", "The type 'Shop.Foo' moved from Shop/Helpers.cs, and the public API shows no difference for it.")]
    [Arguments("public sealed class Foo", "MA09", null)]
    public void Combine_When_ATypeMovedToAnotherFile_Then_ItShouldBeOneChangeAtItsNewPlace(string newDeclaration, string expectedRule, string? expectedMessage)
    {
        using var repository = new SampleRepository();
        const string Helpers = "namespace Shop;\n\npublic class Foo\n{\n    public void Run() { }\n\n    private void Log() { }\n}\n\npublic class Bar { }\n";
        const string FooPath = "Shop/Foo.cs";
        var basePackage = repository.Build("1.0.0", ("Shop/Helpers.cs", Helpers));
        var (helpersChange, _) = repository.Change("Shop/Helpers.cs", Helpers, "namespace Shop;\n\npublic class Bar { }\n");
        var fooPath = repository.Write(FooPath, "namespace Shop;\n\n" + newDeclaration + "\n{\n    public void Run() { }\n\n    private void Log() { }\n}\n");
        var package = repository.Build("2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(helpersChange, new AddedFile(fooPath)), [package], repository.Options).GetPackage("Shop")!);

        var finding = result.Findings.Should().ContainSingle().Subject;
        finding.Rule.Id.Should().Be(expectedRule);
        finding.Location.Should().Be(new SourceLocation(FooPath, 3));
        if (expectedMessage != null)
        {
            finding.Message.Should().Be(expectedMessage);
        }
    }

    [Test]
    public void Combine_When_AFindingOfAMemberWithADeclarationOfItsOwnHasNoChange_Then_TheChangeOfItsTypeShouldStay()
    {
        using var repository = new SampleRepository();
        const string Sender = "namespace Shop;\n\npublic class Order\n{\n    public void Send(string name) { }\n}\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Sender));
        var (change, package) = repository.Change(OrderPath, Sender, "#nullable disable\n" + Sender.Replace("public class Order", "public partial class Order"), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().Contain(x => x.Rule != VersioningRules.BodyChanged);
        result.Findings.Should().ContainSingle(x => x.Rule == VersioningRules.BodyChanged).Which.Subject.Should().Be("Shop.Order");
    }

    [Test]
    public void Combine_When_ATypeChangedAndAPrivateMemberWasAdded_Then_TheMemberShouldStillBeAChange()
    {
        using var repository = new SampleRepository();
        var basePackage = repository.Build("1.0.0", (OrderPath, Order));
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public class Order", "public sealed class Order").Replace("    public void Cancel() { }", "    public void Cancel() { }\n\n    private void Log() { }"), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().Contain(x => x.Subject == "T:Shop.Order" && x.Location == new SourceLocation(OrderPath, 3));
        result.Findings.Should().ContainSingle(x => x.Rule == VersioningRules.NonPublicChanged).Which.Message.Should().Be("The method 'Shop.Order.Log' was added, and the public API shows no difference for it.");
    }

    [Test]
    public void Combine_When_AFindingHasNoChangeOfItsOwn_Then_ItShouldNotTakeTheChangeOfAnotherOverload()
    {
        using var repository = new SampleRepository();
        const string Overloads = "namespace Shop;\n\npublic class Order\n{\n    public void Send(string name) { }\n\n    private void Send(int count, int times) { }\n}\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Overloads));
        var (change, package) = repository.Change(OrderPath, Overloads, "#nullable disable\n" + Overloads.Replace("private void Send(int count, int times) { }", "private void Send(int count, int times) { System.Console.WriteLine(); }"), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().ContainSingle(x => x.Rule == VersioningRules.BodyChanged).Which.Location.Should().Be(new SourceLocation(OrderPath, 8));
        result.Findings.Where(x => x.Rule != VersioningRules.BodyChanged).Should().NotBeEmpty().And.AllSatisfy(x => x.Location.Should().NotBe(new SourceLocation(OrderPath, 8)));
    }

    [Test]
    public void Combine_When_TheParametersOfADelegateChanged_Then_TheFindingsShouldBeAtTheDelegate()
    {
        using var repository = new SampleRepository();
        const string Handler = "namespace Shop;\n\npublic delegate void Handler(int count);\n";
        var basePackage = repository.Build("1.0.0", (OrderPath, Order), ("Shop/Handler.cs", Handler));
        var (change, package) = repository.Change("Shop/Handler.cs", Handler, Handler.Replace("int count", "int count, int times"), "2.0.0");

        var result = SourceComparer.Combine(PackageComparer.Compare(basePackage, package), SourceComparer.Compare(new ChangeSet(change), [package], repository.Options).GetPackage("Shop")!);

        result.Findings.Should().NotBeEmpty().And.AllSatisfy(x => x.Location.Should().Be(new SourceLocation("Shop/Handler.cs", 3)));
        result.Findings.Should().NotContain(x => x.Rule.Level == ChangeLevel.Patch);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public void Compare_When_TheRepositoryIsGivenThroughALink_Then_TheChangedFileShouldBeFound(bool isMapped, bool isChangeThroughLink)
    {
        using var repository = new SampleRepository();
        var (change, package) = repository.Change(OrderPath, Order, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"), isMapped: isMapped);
        var linkPath = repository.CreateLink();

        // Git names the changed files by their physical directories, a change source plugin may not, and the root that was given goes through the link.
        var result = SourceComparer.Compare(new ChangeSet(isChangeThroughLink ? new ModifiedFile(Path.Combine(linkPath, OrderPath), Order) : change), [package], new SourceComparisonOptions(linkPath));

        var sourceChange = result.GetPackage("Shop")!.Changes.Should().ContainSingle().Subject;
        sourceChange.Rule.Should().Be(VersioningRules.BodyChanged);
        sourceChange.Location.Should().Be(new SourceLocation(OrderPath, 5));
    }

    [Test]
    public void Compare_When_TheBuildNamedTheSourcesThroughALink_Then_TheChangedFileShouldBeFound()
    {
        using var repository = new SampleRepository();
        var path = repository.Write(OrderPath, Order.Replace("public void Send() { }", "public void Send() { System.Console.WriteLine(); }"));
        var linkPath = repository.CreateLink();

        // The project file is found from the debug information alone, because no project has the name of the assembly.
        var package = repository.Read(new SamplePackage("Shop", "1.0.1").WithSources("net10.0", [Path.Combine(linkPath, OrderPath)], assemblyName: "Shop.Core"));

        var result = SourceComparer.Compare(new ChangeSet(new ModifiedFile(path, Order)), [package], repository.Options);

        result.GetPackage("Shop")!.Changes.Should().ContainSingle().Which.Rule.Should().Be(VersioningRules.BodyChanged);
        result.UnshippedFiles.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_ASourceFileWasRenamedToAFileThatIsNotCompiledAndItsTextIsNotKnown_Then_ChangeShouldBePatchAndNotAnalyzed()
    {
        using var repository = new SampleRepository();
        repository.Write(OrderPath, Order);
        var newPath = repository.Write("Shop/Helper.cs.txt", "namespace Shop;\n\ninternal static class Helper { }\n");
        var package = repository.Build("1.0.1");

        var result = SourceComparer.Compare(new ChangeSet(new RenamedFile(repository.GetPath("Shop/Helper.cs"), newPath, null)), [package], repository.Options);

        var changes = result.GetPackage("Shop")!;
        changes.Level.Should().Be(ChangeLevel.Patch);
        changes.Changes.Should().ContainSingle().Which.Message.Should().Be("The file changed, and its text before the change is not known, so its declarations are not compared.");
    }

    private static string Describe(SourceChange change)
    {
        // Records are compared field by field, because two value arrays with the same items are not always equal.
        return $"{change.Rule.Id} | {change.Subject} | {change.Message} | {change.Assembly} | {string.Join(", ", change.Frameworks)} | {change.Location}";
    }
}
