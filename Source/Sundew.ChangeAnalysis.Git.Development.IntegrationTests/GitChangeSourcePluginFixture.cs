// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSourcePluginFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git.Development.IntegrationTests;

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests the values that choose the changes that a tool gets from git.
/// </summary>
public class GitChangeSourcePluginFixture
{
    private const string First = "public class Calculator { public int Add() { return 1; } }";
    private const string Second = "public class Calculator { public int Add() { return 2; } }";
    private const string CalculatorPath = "Source/Shop/Calculator.cs";

    [Test]
    [Arguments("")]
    [Arguments("tag:")]
    [Arguments("commit:")]
    public void Create_When_ValueNamesNothing_Then_ResultShouldSayWhatIsRequired(string value)
    {
        var testee = new GitChangeSourcePlugin();

        var result = testee.Create(value, ".");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("is required after");
    }

    [Test]
    public async Task Create_When_ValueIsATagPattern_Then_ChangesShouldBeSinceTheLatestTagThatMatches()
    {
        using var repository = new TemporaryRepository();
        var path = repository.Write(CalculatorPath, First);
        var release = repository.Commit("First");
        repository.Git("tag", "v.1.0.0");
        repository.Write(CalculatorPath, Second);
        var testee = new GitChangeSourcePlugin();

        var result = await testee.Create("tag:v.*", repository.Path).Value!.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().Equal(new ModifiedFile(path, First, Second));
        result.Value.Bases.Should().Equal(new ChangeBase(release, "v.1.0.0"));
        result.Value.RootDirectory.Should().Be(repository.Path);
    }

    [Test]
    public void GetRootDirectory_When_PathGoesThroughALink_Then_RootShouldBeTheRepositoryThatGitFinds()
    {
        // A link in one repository that leads into another: git is run in the other one, and so is the tool.
        using var outer = new TemporaryRepository();
        using var inner = new TemporaryRepository();
        inner.Write(CalculatorPath, First);
        var intoInner = outer.GetPath("Libraries/Inner");
        var toInnerRoot = outer.GetPath("Libraries/InnerRoot");
        Directory.CreateDirectory(outer.GetPath("Libraries"));
        try
        {
            CreateLink(intoInner, inner.GetPath("Source"));
            CreateLink(toInnerRoot, inner.Path);
            var testee = new GitChangeSourcePlugin();

            var intoInnerRoot = testee.GetRootDirectory(intoInner);
            var toInnerRootRoot = testee.GetRootDirectory(toInnerRoot);
            var outerRoot = testee.GetRootDirectory(outer.GetPath("Libraries"));

            intoInnerRoot.Should().Be(inner.Path);
            outer.Git("-C", intoInner, "rev-parse", "--show-toplevel").Trim().Replace('/', Path.DirectorySeparatorChar).Should().BeEquivalentTo(inner.Path);

            // A link to the root of a repository is that repository as the path spells it.
            toInnerRootRoot.Should().Be(toInnerRoot);
            outerRoot.Should().Be(outer.Path);
        }
        finally
        {
            // Only the links are deleted, not what they lead to.
            foreach (var link in new[] { intoInner, toInnerRoot })
            {
                if (Directory.Exists(link))
                {
                    Directory.Delete(link, false);
                }
            }
        }
    }

    [Test]
    [Arguments("v.1.1.0", 1)]
    [Arguments("commit:v.1.1.0", 2)]
    public async Task Create_When_RevisionIsNotOnTheHistoryOfTheCheckedOutCommit_Then_ThePrefixShouldDecideWhetherWhatOnlyItHasIsIncluded(string value, int expectedCount)
    {
        // A release that was made from a branch of its own, which main has moved on from.
        using var repository = new TemporaryRepository();
        repository.Write(CalculatorPath, First);
        repository.Commit("First");
        repository.Git("checkout", "-b", "release/1.1");
        repository.Write(CalculatorPath, Second);
        repository.Commit("Release");
        repository.Git("tag", "v.1.1.0");
        repository.Git("checkout", "main");
        var mainPath = repository.Write("Source/Shop/Main.cs", "public class Main;");
        repository.Commit("Main");
        var testee = new GitChangeSourcePlugin();

        var result = await testee.Create(value, repository.Path).Value!.GetChangesAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileChanges.Should().HaveCount(expectedCount).And.Contain(new AddedFile(mainPath, "public class Main;"));
    }

    private static void CreateLink(string path, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            // A junction needs no privilege, unlike a symbolic link.
            using var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", path, target]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            process.WaitForExit();
            process.ExitCode.Should().Be(0);
        }
        else
        {
            Directory.CreateSymbolicLink(path, target);
        }
    }
}
