// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// A declaration of a source file: a member, what a type declares outside of its members, or what a file has outside of its types, such as its using directives.
/// It is the smallest piece of a file that a change is attributed to. Two versions of a file are compared by their declarations and not by their lines:
/// a declaration is identified by its names, and it has changed when its tokens have. <see cref="DeclarationChange"/> compares them.
/// </summary>
/// <param name="Key">The key that identifies the declaration within its file by its names and not by its position.</param>
/// <param name="Kind">The kind of the declaration.</param>
/// <param name="Name">The name of the declared member or type.</param>
/// <param name="ContainerKey">The key of the declaration of the type that contains the declaration, if there is one.</param>
/// <param name="ContainerMetadataName">The metadata name of the type that contains the declaration, if there is one.</param>
/// <param name="MetadataName">The metadata name of the type that is declared, if the declaration is one of a type.</param>
/// <param name="IsPrivate">A value indicating whether what is declared can only be used by the type that contains it.</param>
/// <param name="IsConstant">A value indicating whether a constant or a member of an enum is declared, which a compiler replaces by its value where it is used.</param>
/// <param name="Hash">The hash of the tokens of the declaration. Whitespace, comments and code that is disabled by a directive are not tokens.
/// For a member of an enum that is declared without a value it includes what the value is computed from, see <see cref="ImplicitEnumValue"/>.</param>
/// <param name="Line">The line of the declaration in its text, counted from one: the line of the name of what is declared, or of its first token when it declares nothing with a name.
/// It is zero when the line is not known. Whether a declaration has changed is told by its hash, which its line is no part of.</param>
public sealed record SourceDeclaration(
    string Key,
    DeclarationKind Kind,
    string Name,
    string? ContainerKey,
    string? ContainerMetadataName,
    string? MetadataName,
    bool IsPrivate,
    bool IsConstant,
    ulong Hash,
    int Line = 0)
{
    /// <summary>
    /// Gets the declarations of the specified source text.
    /// </summary>
    /// <param name="text">The text of a C# source file.</param>
    /// <param name="parseOptions">The options the project of the file parses it with, which decide what code its directives disable.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The declarations in the order they are declared. A type that the text declares in parts is a single declaration.</returns>
    public static ImmutableArray<SourceDeclaration> Parse(string text, CSharpParseOptions parseOptions, CancellationToken cancellationToken = default)
    {
        var compilationUnit = CSharpSyntaxTree.ParseText(text, parseOptions, cancellationToken: cancellationToken).GetCompilationUnitRoot(cancellationToken);
        var units = DeclarationUnits.Get(compilationUnit);
        var hashes = DeclarationUnits.GetHashes(units);
        var keys = new HashSet<string>();
        var declarations = ImmutableArray.CreateBuilder<SourceDeclaration>();
        foreach (var unit in units)
        {
            if (keys.Add(unit.Key))
            {
                declarations.Add(Create(unit, hashes[unit.Key]));
            }
        }

        return declarations.ToImmutable();
    }

    /// <summary>
    /// Creates the declaration of the specified unit.
    /// </summary>
    /// <param name="unit">The unit.</param>
    /// <param name="hash">The hash of the tokens of the units of its key.</param>
    /// <returns>The declaration.</returns>
    public static SourceDeclaration Create(DeclarationUnit unit, ulong hash)
    {
        return new SourceDeclaration(unit.Key, unit.Kind, unit.Name, unit.ContainerKey, unit.ContainerMetadataName, unit.MetadataName, unit.IsPrivate, unit.IsConstant, hash, unit.Line);
    }
}
