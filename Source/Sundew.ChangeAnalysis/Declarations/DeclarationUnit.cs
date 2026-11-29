// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationUnit.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// The smallest piece of a file that a change is attributed to and that references are collected for:
/// a member, or what a type declares outside of its members.
/// </summary>
/// <param name="Key">The key that identifies the unit within its file by its names and not by its position, so that the two versions of a file can be compared.</param>
/// <param name="Kind">The kind of the unit.</param>
/// <param name="Name">The name of the declared member or type.</param>
/// <param name="ContainerKey">The key of the unit of the type that contains the unit, if there is one.</param>
/// <param name="ContainerMetadataName">The metadata name of the type that contains the unit, if there is one.</param>
/// <param name="MetadataName">The metadata name of the type the unit declares, if it declares one.</param>
/// <param name="IsPrivate">A value indicating whether what the unit declares can only be used by the type that contains it.</param>
/// <param name="IsConstant">A value indicating whether the unit declares a constant or a member of an enum, which a compiler replaces by its value where it is used.</param>
/// <param name="Node">The type declaration, the member declaration, the variable declarator of a field or the compilation unit.</param>
public sealed record DeclarationUnit(
    string Key,
    DeclarationKind Kind,
    string Name,
    string? ContainerKey,
    string? ContainerMetadataName,
    string? MetadataName,
    bool IsPrivate,
    bool IsConstant,
    SyntaxNode Node)
{
    /// <summary>
    /// Gets where the unit has its value from, when it declares a member of an enum without a value. It is <c>null</c> for every other unit.
    /// </summary>
    public ImplicitEnumValue? ImplicitValue { get; init; }

    /// <summary>
    /// Gets the line of the unit in its file, counted from one: the line of the name of what it declares, or of its first token when it declares nothing with a name.
    /// </summary>
    public int Line => this.GetLineToken().GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    /// <summary>
    /// Gets the symbol that the unit declares.
    /// </summary>
    /// <param name="semanticModel">The semantic model of the syntax tree of the unit.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The declared symbol, if there is one. The using directives of a file declare none.</returns>
    public ISymbol? GetSymbol(SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        switch (this.Kind)
        {
            case DeclarationKind.UsingDirectives:
                return null;
            case DeclarationKind.AssemblyAttributes:
                return semanticModel.Compilation.Assembly;
            case DeclarationKind.TopLevelStatements:
                return semanticModel.GetDeclaredSymbol((CompilationUnitSyntax)this.Node, cancellationToken);
            default:
                // What an extension block declares outside of its members belongs to the class that contains the block.
                var symbol = semanticModel.GetDeclaredSymbol(this.Node, cancellationToken);
                return symbol is INamedTypeSymbol { IsExtension: true } ? symbol.ContainingType : symbol;
        }
    }

    /// <summary>
    /// Gets the tokens that make up the unit. Whitespace, comments and code that is disabled by a directive are not tokens.
    /// </summary>
    /// <returns>The tokens.</returns>
    public IEnumerable<SyntaxToken> GetTokens()
    {
        switch (this.Node)
        {
            case BaseTypeDeclarationSyntax typeDeclaration when !typeDeclaration.OpenBraceToken.IsKind(SyntaxKind.None):
                // The members are units of their own, so a type is what is left when they are taken out.
                var membersStart = typeDeclaration.OpenBraceToken.Span.End;
                var membersEnd = typeDeclaration.CloseBraceToken.IsKind(SyntaxKind.None) ? typeDeclaration.Span.End : typeDeclaration.CloseBraceToken.SpanStart;
                return typeDeclaration.DescendantTokens().Where(x => x.SpanStart < membersStart || x.SpanStart >= membersEnd);
            case VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax fieldDeclaration } variableDeclarator:
                // The fields of a declaration share its attributes, modifiers and type.
                return fieldDeclaration.AttributeLists.SelectMany(x => x.DescendantTokens())
                    .Concat(fieldDeclaration.Modifiers)
                    .Concat(fieldDeclaration.Declaration.Type.DescendantTokens())
                    .Concat(variableDeclarator.DescendantTokens());
            case CompilationUnitSyntax compilationUnit when this.Kind == DeclarationKind.UsingDirectives:
                return DeclarationUnits.GetDirectives(compilationUnit).SelectMany(x => x.DescendantTokens());
            case CompilationUnitSyntax compilationUnit when this.Kind == DeclarationKind.TopLevelStatements:
                return compilationUnit.Members.OfType<GlobalStatementSyntax>().SelectMany(x => x.DescendantTokens());
            case CompilationUnitSyntax compilationUnit:
                return compilationUnit.AttributeLists.SelectMany(x => x.DescendantTokens());
            default:
                return this.Node.DescendantTokens();
        }
    }

    private SyntaxToken GetLineToken()
    {
        return this.Node switch
        {
            // An extension block has no name of its own.
            TypeDeclarationSyntax typeDeclaration => typeDeclaration.Identifier.IsKind(SyntaxKind.None) ? typeDeclaration.Keyword : typeDeclaration.Identifier,
            BaseTypeDeclarationSyntax typeDeclaration => typeDeclaration.Identifier,
            DelegateDeclarationSyntax delegateDeclaration => delegateDeclaration.Identifier,
            MethodDeclarationSyntax methodDeclaration => methodDeclaration.Identifier,
            ConstructorDeclarationSyntax constructorDeclaration => constructorDeclaration.Identifier,
            DestructorDeclarationSyntax destructorDeclaration => destructorDeclaration.Identifier,
            OperatorDeclarationSyntax operatorDeclaration => operatorDeclaration.OperatorToken,
            ConversionOperatorDeclarationSyntax conversionDeclaration => conversionDeclaration.ImplicitOrExplicitKeyword,
            PropertyDeclarationSyntax propertyDeclaration => propertyDeclaration.Identifier,
            IndexerDeclarationSyntax indexerDeclaration => indexerDeclaration.ThisKeyword,
            EventDeclarationSyntax eventDeclaration => eventDeclaration.Identifier,
            VariableDeclaratorSyntax variableDeclarator => variableDeclarator.Identifier,
            EnumMemberDeclarationSyntax enumMember => enumMember.Identifier,
            CompilationUnitSyntax compilationUnit when this.Kind == DeclarationKind.UsingDirectives => DeclarationUnits.GetDirectives(compilationUnit).First().GetFirstToken(),
            CompilationUnitSyntax compilationUnit when this.Kind == DeclarationKind.TopLevelStatements => compilationUnit.Members.OfType<GlobalStatementSyntax>().First().GetFirstToken(),
            CompilationUnitSyntax { AttributeLists.Count: > 0 } compilationUnit => compilationUnit.AttributeLists[0].GetFirstToken(),
            _ => this.Node.GetFirstToken(),
        };
    }
}
