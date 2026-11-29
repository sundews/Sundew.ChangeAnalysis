// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ModifiedDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A declaration that both versions of a source file have, and whose tokens differ.
/// The two have the same key, except for a member whose parameters changed: its parameters are part of its key.
/// </summary>
/// <param name="OldDeclaration">The declaration as it was.</param>
/// <param name="Declaration">The declaration as it is.</param>
public sealed record ModifiedDeclaration(SourceDeclaration OldDeclaration, SourceDeclaration Declaration);
