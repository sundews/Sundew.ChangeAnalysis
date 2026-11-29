// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceDeclarationFixture.cs" company="Sundews">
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
/// Tests the declarations that a source text is split into.
/// </summary>
public class SourceDeclarationFixture
{
    [Test]
    public void Parse_Then_ResultShouldBeTheDeclarationsWithTheLinesOfTheirNames()
    {
        const string text = """
            namespace Shop;

            using System;

            [Serializable]
            public class Calculator
            {
                public int Add(int left, int right)
                {
                    return left + right;
                }

                [Obsolete]
                private int Negate(int value) => -value;
            }
            """;

        var result = SourceDeclaration.Parse(text, CSharpParseOptions.Default);

        result.Select(x => (x.Kind, x.Name, x.Line, x.IsPrivate)).Should().Equal(
            (DeclarationKind.UsingDirectives, string.Empty, 3, false),
            (DeclarationKind.Type, "Calculator", 6, false),
            (DeclarationKind.Method, "Add", 8, false),
            (DeclarationKind.Method, "Negate", 14, true));
        result[1].MetadataName.Should().Be("Shop.Calculator");
        result[2].ContainerMetadataName.Should().Be("Shop.Calculator");
        result[2].ContainerKey.Should().Be(result[1].Key);
    }

    [Test]
    public void Parse_When_FileHasMoreThanTypes_Then_EachPieceShouldBeADeclaration()
    {
        const string text = """
            using System;
            [assembly: CLSCompliant(true)]
            Console.WriteLine("Hello");
            public class Order
            {
                public int
                    First,
                    Second;

                public const int Limit = 10;
            }

            public enum Level
            {
                Low,
                High,
            }
            """;

        var result = SourceDeclaration.Parse(text, CSharpParseOptions.Default);

        result.Select(x => (x.Kind, x.Name, x.Line, x.IsConstant)).Should().Equal(
            (DeclarationKind.UsingDirectives, string.Empty, 1, false),
            (DeclarationKind.AssemblyAttributes, string.Empty, 2, false),
            (DeclarationKind.TopLevelStatements, string.Empty, 3, false),
            (DeclarationKind.Type, "Order", 4, false),
            (DeclarationKind.Field, "First", 7, false),
            (DeclarationKind.Field, "Second", 8, false),
            (DeclarationKind.Field, "Limit", 10, true),
            (DeclarationKind.Type, "Level", 13, false),
            (DeclarationKind.EnumMember, "Low", 15, true),
            (DeclarationKind.EnumMember, "High", 16, true));
    }

    [Test]
    public void Parse_When_TypeIsDeclaredInPartsInOneFile_Then_ItShouldBeOneDeclarationAtItsFirstPart()
    {
        const string text = """
            public partial class Order
            {
                public int Number;
            }

            public partial class Order
            {
                public string Customer = string.Empty;
            }
            """;

        var result = SourceDeclaration.Parse(text, CSharpParseOptions.Default);

        result.Select(x => (x.Kind, x.Name, x.Line)).Should().Equal(
            (DeclarationKind.Type, "Order", 1),
            (DeclarationKind.Field, "Number", 3),
            (DeclarationKind.Field, "Customer", 8));
    }
}
