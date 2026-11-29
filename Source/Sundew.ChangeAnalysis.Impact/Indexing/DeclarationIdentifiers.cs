// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationIdentifiers.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Immutable;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A declaration of a source file and the names it uses, of those that were looked for. See <see cref="SourceIdentifiers"/>.
/// </summary>
/// <param name="Declaration">The declaration.</param>
/// <param name="Identifiers">The names the declaration uses, each with what it is qualified with.</param>
internal sealed record DeclarationIdentifiers(SourceDeclaration Declaration, ImmutableArray<QualifiedIdentifier> Identifiers);
