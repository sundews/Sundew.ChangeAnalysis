// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectIndex.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Immutable;

/// <summary>
/// The index of a project: everything an impact analysis needs to know about the project, so that it does not need the compilation of the project.
/// A project is indexed from the assembly that it was compiled to, or from its compilation by <see cref="ProjectIndexer"/>.
/// A project that is built for several target frameworks has an index for each of them.
/// </summary>
/// <param name="AssemblyName">The name of the assembly of the project.</param>
/// <param name="ProjectFilePath">The path of the project file, if it is known. A change of that file impacts the project as a whole.</param>
/// <param name="LanguageVersion">The C# language version the files of the project are parsed with, such as <c>14.0</c> or <c>preview</c>.</param>
/// <param name="PreprocessorSymbols">The preprocessor symbols the files of the project are parsed with, which decide what code their directives disable.</param>
/// <param name="ReferencedAssemblies">The names of the assemblies of the code base that the project references.</param>
/// <param name="Symbols">The symbols that the project declares or depends on, ordered by id.</param>
/// <param name="Files">The source files of the project and what they declare.</param>
/// <param name="Dependencies">The dependencies of the symbols that the project declares.</param>
/// <param name="EntryPoints">The entry points of the project.</param>
public sealed record ProjectIndex(
    string AssemblyName,
    string? ProjectFilePath,
    string LanguageVersion,
    ImmutableArray<string> PreprocessorSymbols,
    ImmutableArray<string> ReferencedAssemblies,
    ImmutableArray<IndexedSymbol> Symbols,
    ImmutableArray<IndexedFile> Files,
    ImmutableArray<IndexedDependency> Dependencies,
    ImmutableArray<IndexedEntryPoint> EntryPoints)
{
    /// <summary>
    /// The position that stands for no symbol and no declaration.
    /// </summary>
    public const int None = -1;
}
