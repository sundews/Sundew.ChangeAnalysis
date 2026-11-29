// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// The change of a declaration between two versions of a source file.
/// The versions are compared by their declarations and not by their lines: a declaration is identified by its names, and it has changed when its tokens have.
/// So a change of whitespace, comments or formatting is no change, and neither is moving a declaration within its file.
/// </summary>
public partial union DeclarationChange(AddedDeclaration, ModifiedDeclaration, RemovedDeclaration)
{
    /// <summary>
    /// Gets the declaration: as it is after the change, and as it was when the change removed it.
    /// </summary>
    public SourceDeclaration Declaration => this switch
    {
        AddedDeclaration addedDeclaration => addedDeclaration.Declaration,
        ModifiedDeclaration modifiedDeclaration => modifiedDeclaration.Declaration,
        RemovedDeclaration removedDeclaration => removedDeclaration.Declaration,
    };

    /// <summary>
    /// Compares the declarations of two versions of a source text.
    /// </summary>
    /// <param name="oldText">The text of the C# source file before the change.</param>
    /// <param name="text">The text of the C# source file after the change.</param>
    /// <param name="parseOptions">The options the project of the file parses it with, which decide what code its directives disable.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes: the added declarations, then the modified ones, then the removed ones.</returns>
    public static ImmutableArray<DeclarationChange> Compare(string oldText, string text, CSharpParseOptions parseOptions, CancellationToken cancellationToken = default)
    {
        return Compare(SourceDeclaration.Parse(oldText, parseOptions, cancellationToken), SourceDeclaration.Parse(text, parseOptions, cancellationToken));
    }

    /// <summary>
    /// Compares the declarations of two versions of a source file.
    /// </summary>
    /// <param name="oldDeclarations">The declarations of the file before the change.</param>
    /// <param name="declarations">The declarations of the file after the change.</param>
    /// <returns>The changes: the added declarations in the order they are declared, then the modified ones, then the removed ones in the order they were declared.</returns>
    public static ImmutableArray<DeclarationChange> Compare(IEnumerable<SourceDeclaration> oldDeclarations, IEnumerable<SourceDeclaration> declarations)
    {
        var oldList = oldDeclarations.ToList();
        var newList = declarations.ToList();
        var oldByKey = new Dictionary<string, SourceDeclaration>(oldList.Count);
        foreach (var oldDeclaration in oldList)
        {
            oldByKey.TryAdd(oldDeclaration.Key, oldDeclaration);
        }

        var newKeys = new HashSet<string>(newList.Count);
        var added = new List<SourceDeclaration>();
        var modified = new List<ModifiedDeclaration>();
        foreach (var declaration in newList)
        {
            if (!newKeys.Add(declaration.Key))
            {
                continue;
            }

            if (!oldByKey.TryGetValue(declaration.Key, out var oldDeclaration))
            {
                added.Add(declaration);
            }
            else if (oldDeclaration.Hash != declaration.Hash)
            {
                modified.Add(new ModifiedDeclaration(oldDeclaration, declaration));
            }
        }

        var removed = oldByKey.Values.Where(x => !newKeys.Contains(x.Key)).ToList();

        // The parameters of a member are part of its key, so a member whose signature changed shows up as removed and added.
        // When a type lost a single member of a name and gained a single one, they are taken to be the same member, which was modified.
        var addedBySignature = added.Where(CanChangeSignature).ToLookup(x => (x.ContainerKey, x.Kind, x.Name));
        foreach (var removedOfSignature in removed.Where(CanChangeSignature).ToLookup(x => (x.ContainerKey, x.Kind, x.Name)))
        {
            var addedOfSignature = addedBySignature[removedOfSignature.Key].ToList();
            if (removedOfSignature.Count() == 1 && addedOfSignature.Count == 1)
            {
                removed.Remove(removedOfSignature.First());
                added.Remove(addedOfSignature[0]);
                modified.Add(new ModifiedDeclaration(removedOfSignature.First(), addedOfSignature[0]));
            }
        }

        var changes = ImmutableArray.CreateBuilder<DeclarationChange>(added.Count + modified.Count + removed.Count);
        foreach (var declaration in added)
        {
            changes.Add(new AddedDeclaration(declaration));
        }

        foreach (var modifiedDeclaration in modified)
        {
            changes.Add(modifiedDeclaration);
        }

        foreach (var declaration in removed)
        {
            changes.Add(new RemovedDeclaration(declaration));
        }

        return changes.MoveToImmutable();
    }

    private static bool CanChangeSignature(SourceDeclaration declaration)
    {
        return declaration.ContainerKey != null && declaration.Kind is DeclarationKind.Method or DeclarationKind.Constructor or DeclarationKind.Operator or DeclarationKind.Indexer;
    }
}
