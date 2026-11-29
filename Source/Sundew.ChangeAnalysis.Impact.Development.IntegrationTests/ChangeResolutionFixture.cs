// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeResolutionFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System;
using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Tests which symbols a change of a file affects: the first step of the analysis, which compares the declarations of the two versions of the file.
/// </summary>
public class ChangeResolutionFixture
{
    private const string Source = """
        namespace App;

        public class Account : Entity
        {
            private const int Limit = 100;
            private readonly int balance = 1, bonus = 2;

            public Account(int balance)
            {
                this.balance = balance;
            }

            static Account()
            {
                Console.WriteLine("static");
            }

            ~Account()
            {
                Console.WriteLine("finalize");
            }

            public event EventHandler? Changed;

            public int Balance => this.balance + this.bonus;

            public string Name { get; set; } = "none";

            public int this[int index]
            {
                get { return index; }
            }

            public static Account operator +(Account left, Account right)
            {
                return left;
            }

            public static implicit operator int(Account account)
            {
                return account.balance;
            }

            [Obsolete("Use Balance")]
            public bool CanWithdraw(int amount, bool isStrict = false)
            {
                bool IsBelow(int limit)
                {
                    return amount <= limit;
                }

                return IsBelow(this.balance + Limit);
            }

            private static int Twice(int value)
            {
                return value * 2;
            }

            public class Statement<TLine>
            {
                public void Print(TLine line)
                {
                    Console.WriteLine(line);
                }
            }
        }

        public class Entity : IDisposable
        {
            void IDisposable.Dispose()
            {
                Console.WriteLine("dispose");
            }
        }

        public enum AccountKind
        {
            Checking = 0,
            Savings = 1,
        }

        public record Point(int X, int Y);
        """;

    [Test]
    [Arguments("return 2 * value;", "return value * 2;", "App.Account.Twice(int)")]
    [Arguments("return amount < limit;", "return amount <= limit;", "App.Account.CanWithdraw(int, bool)")]
    [Arguments("[Obsolete(\"Use it\")]", "[Obsolete(\"Use Balance\")]", "App.Account.CanWithdraw(int, bool)")]
    [Arguments("bool isStrict = true", "bool isStrict = false", "App.Account.CanWithdraw(int, bool)")]
    [Arguments("=> this.balance;", "=> this.balance + this.bonus;", "App.Account.Balance")]
    [Arguments("= \"\";", "= \"none\";", "App.Account.Name")]
    [Arguments("get { return 0; }", "get { return index; }", "App.Account.this[int]")]
    [Arguments("Limit = 50", "Limit = 100", "App.Account.Limit")]
    [Arguments("bonus = 3", "bonus = 2", "App.Account.bonus")]
    [Arguments("this.balance = 0;", "this.balance = balance;", "App.Account.Account(int)")]
    [Arguments("Console.WriteLine(\"s\");", "Console.WriteLine(\"static\");", "App.Account.Account()")]
    [Arguments("Console.WriteLine(\"f\");", "Console.WriteLine(\"finalize\");", "App.Account.~Account()")]
    [Arguments("public event EventHandler Changed;", "public event EventHandler? Changed;", "App.Account.Changed")]
    [Arguments("return right;", "return left;", "App.Account.operator +(App.Account, App.Account)")]
    [Arguments("return 0;", "return account.balance;", "App.Account.implicit operator int(App.Account)")]
    [Arguments("Console.Write(line);", "Console.WriteLine(line);", "App.Account.Statement<TLine>.Print(TLine)")]
    [Arguments("Console.WriteLine(\"d\");", "Console.WriteLine(\"dispose\");", "App.Entity.System.IDisposable.Dispose()")]
    [Arguments("Savings = 2", "Savings = 1", "App.AccountKind.Savings")]
    [Arguments("public class Account\r\n", "public class Account : Entity\r\n", "App.Account")]
    [Arguments("public sealed class Entity", "public class Entity", "App.Entity")]
    [Arguments("record Point(int X);", "record Point(int X, int Y);", "App.Point")]
    public void Analyze_When_DeclarationChanged_Then_ItsSymbolShouldBeAffected(string was, string now, string expectedSymbol)
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was, now));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change, x.FilePath)).Should().Equal((expectedSymbol, SymbolChangeKind.Modified, TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName)));
    }

    [Test]
    [Arguments("return value*2 ;", "return value * 2;")]
    [Arguments("// Doubles the value.\r\n        return value * 2; /* done */", "return value * 2;")]
    [Arguments("\r\n\r\n    private static int Twice(int value)", "\r\n    private static int Twice(int value)")]
    [Arguments("/// <summary>Checks <see cref=\"Twice\"/>.</summary>\r\n    [Obsolete(\"Use Balance\")]", "[Obsolete(\"Use Balance\")]")]
    [Arguments("#region Members\r\n    private const int Limit = 100;\r\n#endregion", "private const int Limit = 100;")]
    public void Analyze_When_OnlyWhitespaceOrCommentsChanged_Then_NothingShouldBeAffected(string was, string now)
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was, now));

        result.AffectedSymbols.Should().BeEmpty();
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_OnlyTheLineEndingsOfAStringThatSpansLinesDiffer_Then_NothingShouldBeAffected()
    {
        var testee = TestCodeBase.Create(
            """
            public class Texts
            {
                public string Get()
                {
                    return @"first
            second";
                }

                [EntryPoint]
                public void Gets() => this.Get();
            }
            """);
        var text = testee.GetText(TestCodeBase.AppName, TestCodeBase.AppFileName);

        // The text that source control keeps of a file can have other line endings than the file that was checked out and built.
        var result = testee.Analyze(new ModifiedFile(TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName), text.ReplaceLineEndings(text.Contains("\r\n", StringComparison.Ordinal) ? "\n" : "\r\n")));

        result.AffectedSymbols.Should().BeEmpty();
        result.ImpactedEntryPoints.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_DeclarationsWereMovedWithinTheFile_Then_NothingShouldBeAffected()
    {
        const string enumDeclaration = """
            public enum AccountKind
            {
                Checking = 0,
                Savings = 1,
            }
            """;
        var testee = TestCodeBase.Create(Source);
        var oldText = Source.Replace(enumDeclaration, string.Empty, StringComparison.Ordinal).Replace("namespace App;", "namespace App;" + Environment.NewLine + enumDeclaration, StringComparison.Ordinal);

        var result = testee.Analyze(new ModifiedFile(TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName), oldText));

        oldText.Should().NotBe(Source);
        result.AffectedSymbols.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_MemberWasAdded_Then_ItShouldBeAffectedAsAdded()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "Checking = 0,", now: "Checking = 0," + Environment.NewLine + "    Savings = 1,"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind, x.Change)).Should().Equal(("App.AccountKind.Savings", CodeSymbolKind.Field, SymbolChangeKind.Added));
    }

    [Test]
    public void Analyze_When_PrivateMemberWasRemoved_Then_NothingShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(
            TestCodeBase.AppName,
            TestCodeBase.AppFileName,
            was: "private static int Unused() { return 0; } private static int Twice(int value)",
            now: "private static int Twice(int value)"));

        result.AffectedSymbols.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_PrivateOverloadWasRemoved_Then_RemainingOverloadsShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(
            TestCodeBase.AppName,
            TestCodeBase.AppFileName,
            was: "private static int Twice(long value) { return 0; } private static int Twice(int value)",
            now: "private static int Twice(int value)"));

        result.GetAffected().Should().Equal("App.Account.Twice(int)");
    }

    [Test]
    public void Analyze_When_PublicMemberWasRemoved_Then_ItsTypeShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(
            TestCodeBase.AppName,
            TestCodeBase.AppFileName,
            was: "public void Close() { } private static int Twice(int value)",
            now: "private static int Twice(int value)"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind, x.Change)).Should().Equal(("App.Account", CodeSymbolKind.Type, SymbolChangeKind.Modified));
    }

    [Test]
    public void Analyze_When_OverrideWasRemoved_Then_TypeAndOverriddenMemberShouldBeAffected()
    {
        var testee = TestCodeBase.Create("""
            public class Shape
            {
                public virtual string Describe() => "shape";
            }

            public class Circle : Shape
            {
            }
            """);

        var result = testee.Analyze(testee.Modified(
            TestCodeBase.AppName,
            TestCodeBase.AppFileName,
            was: "public class Circle : Shape\r\n{ public override string Describe() => \"circle\";",
            now: "public class Circle : Shape\r\n{"));

        result.GetAffected().Should().Equal("Circle", "Shape.Describe()");
    }

    [Test]
    public void Analyze_When_SignatureOfMemberChanged_Then_OnlyTheMemberShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "CanWithdraw(long amount, bool isStrict = false)", now: "CanWithdraw(int amount, bool isStrict = false)"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(("App.Account.CanWithdraw(int, bool)", SymbolChangeKind.Modified));
    }

    [Test]
    [Arguments("return value.HasValue ? 3 : 0;", "return value.HasValue ? 1 : 0;", "Tests.UsesValueType")]
    [Arguments("return value == null ? 0 : 4;", "return value == null ? 0 : 2;", "Tests.UsesReferenceType")]
    public void Analyze_When_OneOfTwoOverloadsThatOnlyDifferInTheirConstraintsChanged_Then_EntryPointsThatUseThatOneShouldBeImpacted(string was, string now, string expectedEntryPoint)
    {
        // The two overloads are written with the same name and the same parameter type, so only their constraints tell their declarations apart.
        var testee = TestCodeBase.Create(
            """
            public static class Lengths
            {
                public static int Get<TValue>(TValue? value)
                    where TValue : struct
                {
                    return value.HasValue ? 1 : 0;
                }

                public static int Get<TValue>(TValue? value)
                    where TValue : class
                {
                    return value == null ? 0 : 2;
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesValueType() => Lengths.Get<int>(1);

                [EntryPoint]
                public void UsesReferenceType() => Lengths.Get("text");
            }
            """);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: was, now: now));

        result.GetImpacted().Should().Equal(expectedEntryPoint);
    }

    [Test]
    public void Analyze_When_MemberWasRenamed_Then_MemberAndItsTypeShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "public bool IsWithdrawable(int amount", now: "public bool CanWithdraw(int amount"));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(
            ("App.Account.CanWithdraw(int, bool)", SymbolChangeKind.Added),
            ("App.Account", SymbolChangeKind.Modified));
    }

    [Test]
    public void Analyze_When_PreviousTextIsUnknown_Then_EverythingTheFileDeclaresShouldBeAffected()
    {
        var testee = TestCodeBase.Create("""
            public class Shape
            {
                private int sides;

                public int Sides => this.sides;
            }

            public enum Kind
            {
                Round,
            }
            """);

        var result = testee.Analyze(new ModifiedFile(TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName), null));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(
            ("Shape", SymbolChangeKind.Modified),
            ("Shape.sides", SymbolChangeKind.Modified),
            ("Shape.Sides", SymbolChangeKind.Modified),
            ("Kind", SymbolChangeKind.Modified),
            ("Kind.Round", SymbolChangeKind.Modified));
    }

    [Test]
    public void Analyze_When_FileWasAdded_Then_EverythingItDeclaresShouldBeAffectedAsAdded()
    {
        var testee = TestCodeBase.Create("""
            public class Shape
            {
                public int Sides => 3;
            }
            """);

        var result = testee.Analyze(new AddedFile(TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName)));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Change)).Should().Equal(("Shape", SymbolChangeKind.Added), ("Shape.Sides", SymbolChangeKind.Added));
    }

    [Test]
    public void Analyze_When_FileWasRenamedWithoutChangingIt_Then_NothingShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(new RenamedFile(TestCodeBase.GetPath(TestCodeBase.AppName, "Old.cs"), TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName), Source));

        result.AffectedSymbols.Should().BeEmpty();
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_FileWithPartOfATypeWasDeleted_Then_TheTypeShouldBeAffected()
    {
        var testee = TestCodeBase.Create("""
            public partial class Shape
            {
                public int Sides => 3;
            }
            """);

        var result = testee.Analyze(new DeletedFile(
            TestCodeBase.GetPath(TestCodeBase.AppName, "Shape.Area.cs"),
            """
            public partial class Shape
            {
                public int Area => 9;
            }

            public class Gone
            {
            }
            """));

        result.GetAffected().Should().Equal("Shape");
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    [Test]
    [Arguments("Other", "public class Gone;")]
    [Arguments("Other", null)]
    [Arguments(TestCodeBase.AppName, null)]
    public void Analyze_When_DeletedFileIsOutsideOfEveryProjectOrItsTextIsUnknown_Then_ChangeShouldBeUnanalyzed(string projectName, string? oldText)
    {
        var testee = TestCodeBase.Create(Source);
        var fileChange = (FileChange)new DeletedFile(TestCodeBase.GetPath(projectName, "Gone.cs"), oldText);

        var result = testee.Analyze(fileChange);

        result.AffectedSymbols.Should().BeEmpty();
        result.UnanalyzedChanges.Should().Equal(fileChange);
    }

    [Test]
    public void Analyze_When_DeletedFileDeclaredWhatIsGone_Then_NothingShouldBeAffected()
    {
        var testee = TestCodeBase.Create(Source);

        var result = testee.Analyze(new DeletedFile(TestCodeBase.GetPath(TestCodeBase.AppName, "Gone.cs"), "public class Gone { public void Leave() { } }"));

        result.AffectedSymbols.Should().BeEmpty();
        result.UnanalyzedChanges.Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_ChangeIsNotTheLatestOne_Then_SymbolsShouldBeFoundByTheirDeclarations()
    {
        const string first = "public class Shape { public int Sides() { return 3; } public int Corners() { return 3; } public int Edges() { return 3; } }";
        const string second = "public class Shape { public int Sides() { return 4; } public int Corners() { return 4; } public int Edges() { return 3; } }";
        var testee = TestCodeBase.Create("""
            // Since the change, the file was reformatted, Edges was changed and Corners was removed.
            public class Shape
            {
                public int Edges()
                {
                    return 5;
                }

                public int Sides()
                {
                    return 4;
                }
            }
            """);

        var result = testee.Analyze(new ModifiedFile(TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName), first, second));

        result.GetAffected().Should().Equal("Shape.Sides()", "Shape");
    }

    [Test]
    [Arguments(new string[0], new string[0])]
    [Arguments(new[] { "FEATURE" }, new[] { "Shape.Sides()" })]
    public void Analyze_When_ChangeIsInCodeThatADirectiveDisables_Then_ItShouldOnlyAffectProjectsThatCompileTheCode(string[] preprocessorSymbols, string[] expectedSymbols)
    {
        var testee = new TestCodeBase(preprocessorSymbols).AddProject(
            TestCodeBase.AppName,
            (TestCodeBase.AppFileName, """
                public class Shape
                {
                #if FEATURE
                    public int Sides() { return 4; }
                #else
                    public int Sides() { return 3; }
                #endif
                }
                """));

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "return 5;", now: "return 4;"));

        result.GetAffected().Should().Equal(expectedSymbols);
    }

    [Test]
    public void Analyze_When_TopLevelStatementsChanged_Then_EntryPointOfTheProgramShouldBeAffected()
    {
        var testee = TestCodeBase.Create("""
            Console.WriteLine("Hello");
            Console.WriteLine("World");
            """);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "\"Hi\"", now: "\"Hello\""));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind)).Should().Equal(("<top-level-statements-entry-point>", CodeSymbolKind.Method));
    }

    [Test]
    public void Analyze_When_AssemblyAttributeChanged_Then_ProjectShouldBeAffected()
    {
        var testee = TestCodeBase.Create("""
            [assembly: System.Reflection.AssemblyMetadata("Key", "Value")]

            public class Shape;
            """);

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "\"Other\"", now: "\"Value\""));

        result.AffectedSymbols.Select(x => (x.Symbol.Name, x.Symbol.Kind)).Should().Equal((TestCodeBase.AppName, CodeSymbolKind.Assembly));
    }

    [Test]
    public void Analyze_When_FileIsPartOfSeveralProjects_Then_SymbolShouldBeAffectedOnce()
    {
        var testee = new TestCodeBase()
            .AddProject(TestCodeBase.AppName, (TestCodeBase.AppFileName, "public class Shape { public int Sides() { return 4; } }"))
            .AddProject(TestCodeBase.AppName, (TestCodeBase.AppFileName, "public class Shape { public int Sides() { return 4; } }"));

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "return 3;", now: "return 4;"));

        result.GetAffected().Should().Equal("Shape.Sides()");
    }
}
