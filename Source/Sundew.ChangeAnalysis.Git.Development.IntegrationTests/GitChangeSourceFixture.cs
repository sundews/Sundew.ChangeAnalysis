// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSourceFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests the changes that are read from git repositories, which the tests create.
/// </summary>
public class GitChangeSourceFixture
{
    private const string First = "public class Calculator { public int Add() { return 1; } }";
    private const string Second = "public class Calculator { public int Add() { return 2; } }";
    private const string Third = "public class Calculator { public int Add() { return 3; } }";
    private const string CalculatorPath = "Source/Shop/Calculator.cs";

    [Test]
    public async Task WriteTreeAsync_When_BaseIsAnEarlierCommit_Then_ItsFilesShouldBeWrittenAsTheyWere()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Write("Source/Shop/Shop.csproj", "<Project />");
        var commit = repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Delete("Source/Shop/Shop.csproj");
        repository.Write("Source/Shop/New.cs", Third);
        repository.Commit("Second");
        using var directory = new TemporaryRepository(isRepository: false);
        var testee = new GitChangeSource(Path.Combine(repository.Path, "Source"), new GitCommit("HEAD"));

        var result = await testee.WriteTreeAsync(new ChangeBase(commit, "First"), Path.Combine(directory.Path, "tree"));

        // The whole tree of the commit is written, also when the change source is for a folder of the repository.
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(2);
        File.ReadAllText(Path.Combine(directory.Path, "tree", "Source", "Shop", "Calculator.cs")).Should().Be(First);
        File.Exists(Path.Combine(directory.Path, "tree", "Source", "Shop", "Shop.csproj")).Should().BeTrue();
        File.Exists(Path.Combine(directory.Path, "tree", "Source", "Shop", "New.cs")).Should().BeFalse();
    }

    [Test]
    public async Task WriteTreeAsync_When_BaseIsUnknown_Then_ResultShouldBeAnError()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Commit("First");
        using var directory = new TemporaryRepository(isRepository: false);
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.WriteTreeAsync(new ChangeBase("0123456789abcdef0123456789abcdef01234567", "Unknown"), Path.Combine(directory.Path, "tree"));

        // What git tells is the error, not that the archive it did not write ended too early.
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<GitError.CommandFailed>();
        result.Error.Message.Should().Contain("archive").And.Contain("0123456789abcdef0123456789abcdef01234567").And.NotContain("end of the stream");
    }

    [Test]
    public async Task WriteTreeAsync_When_AFileCannotBeWrittenWhileGitIsStillWriting_Then_ResultShouldBeAnErrorWithoutWaitingForGit()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);

        // A file after the one that fails, larger than a pipe holds, keeps git writing.
        repository.Write("Source/Shop/Large.txt", new string('x', 4 * 1024 * 1024));
        var commit = repository.Commit("First");
        using var directory = new TemporaryRepository(isRepository: false);
        var tree = Path.Combine(directory.Path, "tree");
        Directory.CreateDirectory(Path.Combine(tree, CalculatorPath));
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.WriteTreeAsync(new ChangeBase(commit, "First"), tree).AsTask().WaitAsync(TimeSpan.FromMinutes(1));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().BeOfType<GitError.TreeNotWritten>();
    }

    [Test]
    public async Task GetChangesAsync_When_CommitModifiedFile_Then_ChangeShouldHaveTheTextBeforeAndAfter()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Second");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Second));
    }

    [Test]
    public async Task GetChangesAsync_When_CommitAddedDeletedAndRenamedFiles_Then_EachChangeShouldBeOfItsKind()
    {
        const string order = "public class Order\n{\n    public int Number { get; set; }\n\n    public string Customer { get; set; } = string.Empty;\n}\n";
        using var repository = new TemporaryRepository();
        var deletedPath = repository.Write(CalculatorPath, First);
        var oldPath = repository.Write("Source/Shop/Order.cs", order);
        repository.Commit("First");
        repository.Delete(CalculatorPath);
        repository.Move("Source/Shop/Order.cs", "Source/Shop/Orders/PurchaseOrder.cs");
        var renamedPath = repository.Write("Source/Shop/Orders/PurchaseOrder.cs", order.Replace("Number", "Id"));
        var addedPath = repository.Write("Source/Shop/Invoice.cs", "public class Invoice;");
        repository.Commit("Second");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.OrderBy(x => x.Path).Should().Equal(
            new DeletedFile(deletedPath, First),
            new AddedFile(addedPath, "public class Invoice;"),
            new RenamedFile(oldPath, renamedPath, order, order.Replace("Number", "Id")));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GetChangesAsync_When_ASourceFileWasRenamedToAFileThatIsNotASourceFile_Then_ItsOldTextShouldBeKnown(bool isCommitted)
    {
        const string helper = "internal static class Helper\n{\n}\n";
        using var repository = new TemporaryRepository();
        var oldPath = repository.Write("Source/Shop/Helper.cs", helper);
        repository.Commit("First");
        repository.Move("Source/Shop/Helper.cs", "Source/Shop/Helper.cs.txt");
        if (isCommitted)
        {
            repository.Commit("Second");
        }
        else
        {
            repository.Git("add", "--all");
        }

        var testee = new GitChangeSource(repository.Path, isCommitted ? new GitCommit("HEAD") : new GitWorkingTree());

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new RenamedFile(oldPath, repository.GetPath("Source/Shop/Helper.cs.txt"), helper, null));
    }

    [Test]
    public async Task GetChangesAsync_When_CommitIsTheFirstOne_Then_EveryFileShouldBeAdded()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new AddedFile(path, First));
    }

    [Test]
    public async Task GetChangesAsync_When_CommitIsNotTheOneThatIsCheckedOut_Then_TextsShouldBeThoseOfTheCommit()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        var commit = repository.Commit("Second");
        repository.Write(CalculatorPath, Third);
        repository.Commit("Third");
        var testee = new GitChangeSource(repository.Path, new GitCommit(commit));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Second));
    }

    [Test]
    public async Task GetChangesAsync_When_SeveralCommitsAreSelected_Then_ChangesOfEachShouldBeIncluded()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Second");
        repository.Write(CalculatorPath, Third);
        repository.Commit("Third");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD~1"), new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Second), new ModifiedFile(path, Second, Third));
    }

    [Test]
    public async Task GetChangesAsync_When_RangeOfCommitsIsSelected_Then_ChangesShouldBeWhatTheCommitsChangedAltogether()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        var first = repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Write("Source/Shop/Temporary.cs", "public class Temporary;");
        repository.Commit("Second");
        repository.Write(CalculatorPath, Third);
        repository.Delete("Source/Shop/Temporary.cs");
        repository.Commit("Third");
        var testee = new GitChangeSource(repository.Path, new GitCommitRange(first));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Third));
    }

    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 2)]
    public async Task GetChangesAsync_When_BranchesHaveDiverged_Then_MergeBaseShouldDecideWhetherTheChangesOfTheOtherBranchAreIncluded(bool fromMergeBase, int expectedCount)
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Write("Source/Shop/Main.cs", "public class Main;");
        repository.Commit("First");
        repository.Git("checkout", "-b", "feature");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Feature");
        repository.Git("checkout", "main");
        repository.Write("Source/Shop/Main.cs", "public class Main { }");
        repository.Commit("Main");
        var testee = new GitChangeSource(repository.Path, new GitCommitRange("main", "feature", fromMergeBase));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().HaveCount(expectedCount).And.Contain(new ModifiedFile(path, First, Second));
    }

    [Test]
    [Arguments(true, 1)]
    [Arguments(false, 2)]
    public async Task GetChangesAsync_When_WorkingTreeIsComparedToBranchThatHasDiverged_Then_MergeBaseShouldDecideWhetherTheChangesOfTheOtherBranchAreIncluded(bool sinceMergeBase, int expectedCount)
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Write("Source/Shop/Main.cs", "public class Main;");
        repository.Commit("First");
        repository.Git("checkout", "-b", "feature");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Feature");
        repository.Git("checkout", "main");
        repository.Write("Source/Shop/Main.cs", "public class Main { }");
        repository.Commit("Main");
        repository.Git("checkout", "feature");
        repository.Write(CalculatorPath, Third);
        var testee = new GitChangeSource(repository.Path, new GitWorkingTree("main", true, sinceMergeBase));

        var result = await testee.GetChangesAsync();

        // What the branch changed includes what is not committed yet.
        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().HaveCount(expectedCount).And.Contain(new ModifiedFile(path, First, Third));
    }

    [Test]
    public async Task GetChangesAsync_When_WorkingTreeIsSelected_Then_ChangesShouldBeWhatIsNotCommitted()
    {
        using var repository = new TemporaryRepository();
        repository.Write(".gitignore", "bin/\n");
        var modifiedPath = repository.Write(CalculatorPath, First);
        var deletedPath = repository.Write("Source/Shop/Order.cs", "public class Order;");
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Delete("Source/Shop/Order.cs");
        var stagedPath = repository.Write("Source/Shop/Staged.cs", "public class Staged;");
        repository.Git("add", "Source/Shop/Staged.cs");
        var untrackedPath = repository.Write("Source/Shop/Untracked.cs", "public class Untracked;");
        repository.Write("Source/Shop/bin/Ignored.cs", "public class Ignored;");
        var testee = new GitChangeSource(repository.Path);

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.OrderBy(x => x.Path).Should().Equal(
            new ModifiedFile(modifiedPath, First, Second),
            new DeletedFile(deletedPath, "public class Order;"),
            new AddedFile(stagedPath, "public class Staged;"),
            new AddedFile(untrackedPath, "public class Untracked;"));
    }

    [Test]
    public async Task GetChangesAsync_When_UntrackedFilesAreExcluded_Then_OnlyChangesOfTrackedFilesShouldBeIncluded()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Write("Source/Shop/Untracked.cs", "public class Untracked;");
        var testee = new GitChangeSource(repository.Path, new GitWorkingTree(IncludeUntracked: false));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Second));
    }

    [Test]
    public async Task GetChangesAsync_When_RepositoryHasNoCommits_Then_EveryFileOfTheWorkingTreeShouldBeAdded()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        var testee = new GitChangeSource(repository.Path, new GitWorkingTree());

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new AddedFile(path, First));
    }

    [Test]
    public async Task GetChangesAsync_When_FileIsNeitherASourceNorAnMSBuildFile_Then_ChangeShouldHaveNoTexts()
    {
        using var repository = new TemporaryRepository();
        var projectPath = repository.Write("Source/Shop/Shop.csproj", "<Project />");
        var dataPath = repository.Write("Source/Shop/prices.json", "[]");
        repository.Commit("First");
        repository.Write("Source/Shop/Shop.csproj", "<Project></Project>");
        repository.Write("Source/Shop/prices.json", "[1]");
        repository.Commit("Second");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        // The texts of MSBuild files tell a change that MSBuild reads from one of comments.
        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.OrderBy(x => x.Path, StringComparer.Ordinal).Should().Equal(new ModifiedFile(projectPath, "<Project />", "<Project></Project>"), new ModifiedFile(dataPath, null));
    }

    [Test]
    public async Task GetChangesAsync_When_PathAndTextHaveSpecialCharacters_Then_TheyShouldBeKept()
    {
        const string oldText = "public class Blåbær { public string Name => \"blåbær\"; }";
        const string text = "public class Blåbær { public string Name => \"blåbærgrød\"; }";
        using var repository = new TemporaryRepository();
        var path = repository.Write("Source/Blå bær/Blåbær.cs", oldText, true);
        repository.Commit("First");
        repository.Write("Source/Blå bær/Blåbær.cs", text, true);
        repository.Commit("Second");
        var testee = new GitChangeSource(repository.GetPath("Source"), new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, oldText, text));
    }

    [Test]
    public async Task GetChangesAsync_When_RevisionDoesNotExist_Then_ResultShouldBeUnknownRevision()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Commit("First");
        var testee = new GitChangeSource(repository.Path, new GitCommitRange("missing"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new GitError.UnknownRevision("missing"));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GetChangesAsync_When_PathIsNotInsideARepository_Then_ResultShouldBeNotARepository(bool exists)
    {
        using var directory = new TemporaryRepository(false);
        var path = exists ? directory.Path : directory.GetPath("Missing");
        var testee = new GitChangeSource(path);

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new GitError.NotARepository(path));
    }

    [Test]
    public async Task GetChangesAsync_When_GitCannotBeStarted_Then_ResultShouldBeGitNotFound()
    {
        using var repository = new TemporaryRepository();
        var testee = new GitChangeSource(repository.Path, new GitChangeSourceOptions { GitExecutable = "git-that-is-not-installed" });

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new GitError.GitNotFound("git-that-is-not-installed"));
    }

    [Test]
    public async Task GetChangesAsync_When_RepositoryIsAShallowClone_Then_ResultShouldBeMissingHistory()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Second");
        using var clone = repository.CloneShallow();
        var testee = new GitChangeSource(clone.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new GitError.MissingHistory("HEAD"));
        result.Error!.Message.Should().Contain("shallow clone");
    }

    [Test]
    public async Task GetChangesAsync_When_CommitIsSelected_Then_BaseShouldBeItsFirstParent()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        var first = repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Second");
        var testee = new GitChangeSource(repository.Path, new GitCommit("HEAD"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bases.Should().Equal(new ChangeBase(first, "HEAD^"));
    }

    [Test]
    public async Task GetChangesAsync_When_SeveralSelectionsAreGiven_Then_ThereShouldBeABaseForEachOfThem()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        var first = repository.Commit("First");
        repository.Write(CalculatorPath, Second);
        var second = repository.Commit("Second");
        repository.Write(CalculatorPath, Third);
        var testee = new GitChangeSource(repository.Path, new GitCommitRange(first), new GitWorkingTree());

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bases.Should().Equal(new ChangeBase(first, first), new ChangeBase(second, "HEAD"));
    }

    [Test]
    public async Task GetChangesAsync_When_WorkingTreeIsComparedFromTheMergeBase_Then_BaseShouldBeTheMergeBaseUnderTheNameThatWasAskedFor()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        var mergeBase = repository.Commit("First");
        repository.Git("checkout", "-b", "feature");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Feature");
        repository.Git("checkout", "main");
        repository.Write("Source/Shop/Main.cs", "public class Main;");
        repository.Commit("Main");
        repository.Git("checkout", "feature");
        var testee = new GitChangeSource(repository.Path, new GitWorkingTree("main", true, true));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bases.Should().Equal(new ChangeBase(mergeBase, "main"));
    }

    [Test]
    public async Task GetChangesAsync_When_RepositoryHasNoCommits_Then_BaseShouldHaveNoName()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        var testee = new GitChangeSource(repository.Path, new GitWorkingTree());

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bases.Should().ContainSingle().Which.Name.Should().BeNull();
    }

    [Test]
    public async Task GetChangesAsync_When_WorkingTreeIsComparedToTheLatestTag_Then_ChangesShouldBeThoseSinceTheTagOfTheHighestVersion()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Git("tag", "v.9.0.0");
        repository.Write(CalculatorPath, Second);
        var release = repository.Commit("Second");
        repository.Git("tag", "--annotate", "v.10.0.0", "--message", "v.10.0.0");
        repository.Git("tag", "other-11.0.0");
        var fixPath = repository.Write("Source/Shop/Fix.cs", "public class Fix;");
        repository.Commit("Third");

        // The tag that was created last, and on the latest commit, is not the one of the highest version.
        repository.Git("tag", "v.9.0.1");
        repository.Write(CalculatorPath, Third);
        var testee = new GitChangeSource(repository.Path, new GitWorkingTreeSinceTag("v.*"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.OrderBy(x => x.Path).Should().Equal(new ModifiedFile(path, Second, Third), new AddedFile(fixPath, "public class Fix;"));
        result.Value.Bases.Should().Equal(new ChangeBase(release, "v.10.0.0"));
    }

    [Test]
    [Arguments(true, "v.2.0.0")]
    [Arguments(false, "v.2.1.0-beta.1")]
    public async Task GetChangesAsync_When_LatestTagIsAPrerelease_Then_TheLatestReleaseShouldBeTheBaseUnlessPrereleasesAreIncluded(bool skipPrereleases, string expectedTag)
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Git("tag", "v.2.0.0-beta.1");
        repository.Write(CalculatorPath, Second);
        var release = repository.Commit("Second");

        // A prerelease of a version comes before the version itself, also when it was tagged later.
        repository.Git("tag", "v.2.0.0");
        repository.Git("tag", "v.2.0.0-rc.1");
        repository.Write(CalculatorPath, Third);
        var prerelease = repository.Commit("Third");
        repository.Git("tag", "v.2.1.0-beta.1");
        var testee = new GitChangeSource(repository.Path, new GitWorkingTreeSinceTag("v.*", SkipPrereleases: skipPrereleases));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.Bases.Should().Equal(new ChangeBase(skipPrereleases ? release : prerelease, expectedTag));
    }

    [Test]
    [Arguments("v.2.0.0-beta.1", true)]
    [Arguments("v.2.0.0", false)]
    [Arguments("release-2.0.0", false)]
    [Arguments("release-2.0.0-rc", true)]
    [Arguments("latest", false)]
    public void IsPrerelease_When_TagIsNamed_Then_ResultShouldTellWhetherItsVersionHasADash(string tagName, bool expectedResult)
    {
        var result = GitWorkingTreeSinceTag.IsPrerelease(tagName);

        result.Should().Be(expectedResult);
    }

    [Test]
    public async Task GetChangesAsync_When_TagIsNotOnTheHistoryOfTheCheckedOutCommit_Then_TheLatestTagThatIsShouldBeTheBase()
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        var first = repository.Commit("First");
        repository.Git("tag", "v.1.0.0");
        repository.Git("checkout", "-b", "release/1.1");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Release");
        repository.Git("tag", "v.1.1.0");
        repository.Git("checkout", "main");
        var mainPath = repository.Write("Source/Shop/Main.cs", "public class Main;");
        repository.Commit("Main");
        var testee = new GitChangeSource(repository.Path, new GitWorkingTreeSinceTag("v.*"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new AddedFile(mainPath, "public class Main;"));
        result.Value.Bases.Should().Equal(new ChangeBase(first, "v.1.0.0"));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GetChangesAsync_When_NoTagMatches_Then_ResultShouldBeNoMatchingTag(bool hasCommit)
    {
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        if (hasCommit)
        {
            repository.Commit("First");
            repository.Git("tag", "other-1.0.0");
        }

        var testee = new GitChangeSource(repository.Path, new GitWorkingTreeSinceTag("v.*"));

        var result = await testee.GetChangesAsync();

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(new GitError.NoMatchingTag("v.*"));
        result.Error!.Message.Should().Contain("fetch the tags");
    }
}
