// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TreeIndex.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Generic;

/// <summary>
/// What a syntax tree contributes to the index of its project. Its symbols are nodes of the symbol table, which get their positions when the index is built.
/// </summary>
/// <param name="Declarations">The declarations of the syntax tree in the order they are declared, one for each key.</param>
/// <param name="Dependencies">The dependencies of the declarations in the order of the declarations.</param>
internal sealed record TreeIndex(List<IndexedDeclaration> Declarations, List<IndexedDependency> Dependencies);
