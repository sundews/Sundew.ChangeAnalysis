// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A declaration of a file as it was when its project was indexed, and the symbol it declares.
/// A declaration is a member, or what a type declares outside of its members. It is the smallest piece of a file that a change is attributed to:
/// it is identified by its names, and it has changed when its tokens have.
/// A member of an enum that is declared without a value has also changed when its value is computed from something else: it counts on from the last member before it that has a value.
/// </summary>
/// <param name="Key">The key that identifies the declaration within its file by its names and not by its position.</param>
/// <param name="Kind">The kind of the declaration.</param>
/// <param name="Name">The name of the declared member or type.</param>
/// <param name="Container">The position in <see cref="IndexedFile.Declarations"/> of the declaration of the type that contains the declaration, or <see cref="ProjectIndex.None"/>.</param>
/// <param name="Symbol">The position in <see cref="ProjectIndex.Symbols"/> of the symbol that is declared, or <see cref="ProjectIndex.None"/>.</param>
/// <param name="Hash">The hash of the tokens of the declaration, and of what the value of a member of an enum is computed from when it is declared without one.</param>
public readonly record struct IndexedDeclaration(string Key, DeclarationKind Kind, string Name, int Container, int Symbol, ulong Hash);
