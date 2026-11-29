// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MergedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A file of an indexed project, with its declarations by key: what the file declared when its project was indexed.
/// </summary>
internal sealed class MergedFile
{
    private Dictionary<string, SourceDeclaration>? sourceDeclarations;

    public MergedFile(IndexedFile file)
    {
        // An index that was read from an assembly knows which files the assembly was compiled from, but not what they declare.
        this.HasDeclarations = !file.Declarations.IsDefault;
        this.File = this.HasDeclarations ? file : file with { Declarations = [] };
        this.DeclarationsByKey = new Dictionary<string, IndexedDeclaration>(this.File.Declarations.Length);
        foreach (var declaration in this.File.Declarations)
        {
            this.DeclarationsByKey.TryAdd(declaration.Key, declaration);
        }
    }

    /// <summary>
    /// Gets the file.
    /// </summary>
    public IndexedFile File { get; }

    /// <summary>
    /// Gets a value indicating whether the index knows the declarations of the file. When it does not, what a declaration declares is found by its names.
    /// </summary>
    public bool HasDeclarations { get; }

    /// <summary>
    /// Gets the declarations of the file by their keys.
    /// </summary>
    public Dictionary<string, IndexedDeclaration> DeclarationsByKey { get; }

    /// <summary>
    /// Gets the declarations of the file the way the declarations of a text are described, so that the two can be compared.
    /// </summary>
    public Dictionary<string, SourceDeclaration> SourceDeclarations
    {
        get
        {
            if (this.sourceDeclarations == null)
            {
                this.sourceDeclarations = new Dictionary<string, SourceDeclaration>(this.File.Declarations.Length);
                foreach (var declaration in this.File.Declarations)
                {
                    var containerKey = declaration.Container == ProjectIndex.None ? null : this.File.Declarations[declaration.Container].Key;
                    this.sourceDeclarations.TryAdd(
                        declaration.Key,
                        new SourceDeclaration(declaration.Key, declaration.Kind, declaration.Name, containerKey, null, null, false, declaration.Kind == DeclarationKind.EnumMember, declaration.Hash));
                }
            }

            return this.sourceDeclarations;
        }
    }
}
