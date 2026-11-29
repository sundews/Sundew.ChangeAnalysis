// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceIdentifiers.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// Where a source file uses some names, such as the name of a constant, as far as the file tells without being compiled.
/// A compiler replaces a constant by its value, so an assembly does not say what uses one. The sources do: by the name of the constant and what it is qualified with.
/// </summary>
/// <param name="Imports">What the using directives of the file make known by another name or without one: the types whose static members they import, and the aliases they declare.</param>
/// <param name="Declarations">The declarations that use at least one of the names, in the order they are declared.</param>
internal sealed record SourceIdentifiers(ImmutableArray<ImportedName> Imports, ImmutableArray<DeclarationIdentifiers> Declarations)
{
    /// <summary>
    /// Finds where the specified source text uses the specified names. What a comment says is not looked at,
    /// and neither is where something else is given one of the names, as a local variable, a parameter or the element of a tuple.
    /// </summary>
    /// <param name="text">The text of a C# source file.</param>
    /// <param name="parseOptions">The options the project of the file parses it with, which decide what code its directives disable.</param>
    /// <param name="names">The names to look for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The imports of the file and the declarations that use the names.</returns>
    public static SourceIdentifiers Find(string text, CSharpParseOptions parseOptions, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default)
    {
        var namesToFind = new HashSet<string>(names, StringComparer.Ordinal);
        var compilationUnit = CSharpSyntaxTree.ParseText(text, parseOptions, cancellationToken: cancellationToken).GetCompilationUnitRoot(cancellationToken);
        var imports = compilationUnit.DescendantNodes(x => x is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<UsingDirectiveSyntax>()
            .Select(GetImport)
            .Where(x => x != null)
            .Select(x => x!)
            .ToImmutableArray();
        if (namesToFind.Count == 0)
        {
            return new SourceIdentifiers(imports, ImmutableArray<DeclarationIdentifiers>.Empty);
        }

        // A key can occur more than once, for a type that is declared in parts in the same file: what its parts use is what the type uses.
        var units = DeclarationUnits.Get(compilationUnit);
        var hashes = DeclarationUnits.GetHashes(units);
        var keys = new List<string>();
        var declarations = new Dictionary<string, (SourceDeclaration Declaration, HashSet<QualifiedIdentifier> Identifiers)>(StringComparer.Ordinal);
        foreach (var unit in units)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (unit.Kind == DeclarationKind.UsingDirectives)
            {
                // What a using directive names is an import of the file, and no use of the name by a declaration.
                continue;
            }

            HashSet<QualifiedIdentifier>? identifiers = null;
            foreach (var token in unit.GetTokens())
            {
                if (token.IsKind(SyntaxKind.IdentifierToken) && namesToFind.Contains(token.ValueText) && GetUse(token) is { } identifier)
                {
                    identifiers ??= new HashSet<QualifiedIdentifier>();
                    identifiers.Add(identifier);
                }
            }

            // A member of an enum without a value counts on from the last member before it that has one. It does not write the name of that member, and uses it all the same.
            if (unit.ImplicitValue?.Source is { } valueSource && namesToFind.Contains(valueSource.Identifier.ValueText))
            {
                identifiers ??= new HashSet<QualifiedIdentifier>();
                identifiers.Add(new QualifiedIdentifier(valueSource.Identifier.ValueText, null));
            }

            if (identifiers == null)
            {
                continue;
            }

            if (declarations.TryGetValue(unit.Key, out var declaration))
            {
                declaration.Identifiers.UnionWith(identifiers);
            }
            else
            {
                keys.Add(unit.Key);
                declarations.Add(unit.Key, (SourceDeclaration.Create(unit, hashes[unit.Key]), identifiers));
            }
        }

        return new SourceIdentifiers(
            imports,
            keys.Select(x => new DeclarationIdentifiers(
                    declarations[x].Declaration,
                    declarations[x].Identifiers.OrderBy(identifier => identifier.Name, StringComparer.Ordinal).ThenBy(identifier => identifier.Qualifier, StringComparer.Ordinal).ToImmutableArray()))
                .ToImmutableArray());
    }

    private static ImportedName? GetImport(UsingDirectiveSyntax usingDirective)
    {
        // A directive that only names a namespace does not make a type known by another name.
        var isStatic = !usingDirective.StaticKeyword.IsKind(SyntaxKind.None);
        if (!isStatic && usingDirective.Alias == null)
        {
            return null;
        }

        var name = GetLastName(usingDirective.NamespaceOrType);
        return name.Length == 0 ? null : new ImportedName(name, usingDirective.Alias?.Name.Identifier.ValueText, isStatic, !usingDirective.GlobalKeyword.IsKind(SyntaxKind.None));
    }

    private static QualifiedIdentifier? GetUse(SyntaxToken token)
    {
        // An identifier is a use of what it names when it is a name in an expression or a type, and not when it names what is declared or set where it is written.
        if (token.Parent is not IdentifierNameSyntax identifierName)
        {
            return null;
        }

        return identifierName.Parent switch
        {
            MemberAccessExpressionSyntax memberAccess when memberAccess.Name == identifierName => new QualifiedIdentifier(token.ValueText, GetLastName(memberAccess.Expression)),
            QualifiedNameSyntax qualifiedName when qualifiedName.Right == identifierName => new QualifiedIdentifier(token.ValueText, GetLastName(qualifiedName.Left)),
            MemberBindingExpressionSyntax => new QualifiedIdentifier(token.ValueText, string.Empty),
            NameColonSyntax or NameEqualsSyntax => null,
            _ => new QualifiedIdentifier(token.ValueText, null),
        };
    }

    private static string GetLastName(SyntaxNode? node)
    {
        // What a name is qualified with is told by its last name: the type in Shop.Limits.Maximum is Limits.
        return node switch
        {
            IdentifierNameSyntax identifierName => identifierName.Identifier.ValueText,
            GenericNameSyntax genericName => genericName.Identifier.ValueText,
            MemberAccessExpressionSyntax memberAccess => GetLastName(memberAccess.Name),
            QualifiedNameSyntax qualifiedName => GetLastName(qualifiedName.Right),
            AliasQualifiedNameSyntax aliasQualifiedName => GetLastName(aliasQualifiedName.Name),
            _ => string.Empty,
        };
    }
}
