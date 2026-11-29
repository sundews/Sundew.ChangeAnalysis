// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Immutable;

/// <summary>
/// A source file of an indexed project and what it declares.
/// </summary>
/// <param name="Path">The path of the file as the compilation knows it. The paths of changed files are matched to it.</param>
/// <param name="Declarations">The declarations of the file in the order they are declared, one for each key.</param>
public sealed record IndexedFile(string Path, ImmutableArray<IndexedDeclaration> Declarations);
