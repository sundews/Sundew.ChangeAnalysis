// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationChangeFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// Tests how the declarations of two versions of a source file are compared.
/// </summary>
public class DeclarationChangeFixture
{
    private const string Added = "Added";
    private const string Modified = "Modified";
    private const string Removed = "Removed";
    private const string Calculator = """
        namespace Shop;

        using System;

        public class Calculator
        {
            public int Add(int left, int right)
            {
                return left + right;
            }

            private int Negate(int value)
            {
                return -value;
            }
        }
        """;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default;

    [Test]
    public void Compare_When_OnlyWhitespaceCommentsAndOrderDiffer_Then_ResultShouldBeEmpty()
    {
        const string text = """
            namespace Shop;

            using System;

            // The calculator of the shop.
            public class Calculator
            {
                private int Negate(int value) { return -value; }

                public int Add(int left, int right)
                {
                    /* Adds the two. */
                    return left +
                        right;
                }
            }
            """;

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_BodyOfAMethodDiffers_Then_MethodShouldBeModifiedAndHaveItsLineInEachVersion()
    {
        var text = "// Moved down by a line.\n" + Calculator.Replace("left + right", "right + left");

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Should().ContainSingle();
        var modified = GetModified(result[0]);
        modified.Declaration.Kind.Should().Be(DeclarationKind.Method);
        modified.Declaration.Name.Should().Be("Add");
        modified.Declaration.ContainerMetadataName.Should().Be("Shop.Calculator");
        modified.OldDeclaration.Line.Should().Be(7);
        modified.Declaration.Line.Should().Be(8);
        modified.OldDeclaration.Key.Should().Be(modified.Declaration.Key);
    }

    [Test]
    public void Compare_When_MemberIsAddedAndAnotherOneRemoved_Then_AddedShouldComeBeforeRemoved()
    {
        var text = Calculator.Replace(
            """
                private int Negate(int value)
                {
                    return -value;
                }
            """,
            "    public int Count { get; set; }");

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Select(x => (GetCase(x), x.Declaration.Kind, x.Declaration.Name, x.Declaration.IsPrivate, x.Declaration.Line)).Should().Equal(
            (Added, DeclarationKind.Property, "Count", false, 12),
            (Removed, DeclarationKind.Method, "Negate", true, 12));
    }

    [Test]
    public void Compare_When_ParametersOfTheOnlyMethodOfANameDiffer_Then_MethodShouldBeModifiedAndNotRemovedAndAdded()
    {
        var text = Calculator.Replace("Add(int left, int right)", "Add(int left, int right, int third)");

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Should().ContainSingle();
        var modified = GetModified(result[0]);
        modified.Declaration.Name.Should().Be("Add");
        modified.OldDeclaration.Key.Should().NotBe(modified.Declaration.Key);
    }

    [Test]
    public void Compare_When_MethodIsReplacedByTwoOverloads_Then_ItShouldBeRemovedAndTheOverloadsAdded()
    {
        var text = Calculator.Replace(
            """
                public int Add(int left, int right)
                {
                    return left + right;
                }
            """,
            """
                public long Add(long left, long right) => left + right;

                public double Add(double left, double right) => left + right;
            """);

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Select(x => (GetCase(x), x.Declaration.Name)).Should().Equal((Added, "Add"), (Added, "Add"), (Removed, "Add"));
    }

    [Test]
    public void Compare_When_UsingDirectiveIsAdded_Then_UsingDirectivesShouldBeModified()
    {
        var text = Calculator.Replace("using System;", "using System;\nusing System.Linq;");

        var result = DeclarationChange.Compare(Calculator, text, ParseOptions);

        result.Select(x => (GetCase(x), x.Declaration.Kind, x.Declaration.Line)).Should().Equal((Modified, DeclarationKind.UsingDirectives, 3));
    }

    [Test]
    public void Compare_When_FirstUsingDirectiveIsAdded_Then_UsingDirectivesShouldBeAdded()
    {
        const string oldText = "public class Order;";
        const string text = "using System;\n\npublic class Order;";

        var result = DeclarationChange.Compare(oldText, text, ParseOptions);

        result.Select(x => (GetCase(x), x.Declaration.Kind, x.Declaration.Line)).Should().Equal((Added, DeclarationKind.UsingDirectives, 1));
    }

    [Test]
    public void Compare_When_EnumMemberIsInsertedBeforeAMemberWithoutAValue_Then_ThatMemberShouldBeModified()
    {
        const string oldText = "public enum Level { Low, High }";
        const string text = "public enum Level { Low, Medium, High }";

        var result = DeclarationChange.Compare(oldText, text, ParseOptions);

        result.Select(x => (GetCase(x), x.Declaration.Kind, x.Declaration.Name)).Should().Equal(
            (Added, DeclarationKind.EnumMember, "Medium"),
            (Modified, DeclarationKind.EnumMember, "High"));
    }

    [Test]
    public void Compare_When_CodeThatADirectiveDisablesDiffers_Then_ResultShouldBeEmpty()
    {
        const string oldText = "public class Order\n{\n#if LEGACY\n    public int Number;\n#endif\n}";
        const string text = "public class Order\n{\n#if LEGACY\n    public long Number;\n#endif\n}";

        var result = DeclarationChange.Compare(oldText, text, ParseOptions);
        var legacyResult = DeclarationChange.Compare(oldText, text, ParseOptions.WithPreprocessorSymbols("LEGACY"));

        result.Should().BeEmpty();
        legacyResult.Select(x => (GetCase(x), x.Declaration.Name)).Should().Equal((Modified, "Number"));
    }

    private static string GetCase(DeclarationChange change)
    {
        return change switch
        {
            AddedDeclaration => Added,
            ModifiedDeclaration => Modified,
            RemovedDeclaration => Removed,
        };
    }

    private static ModifiedDeclaration GetModified(DeclarationChange change)
    {
        return change is ModifiedDeclaration modified ? modified : throw new System.InvalidOperationException("The change is not a modification.");
    }
}
