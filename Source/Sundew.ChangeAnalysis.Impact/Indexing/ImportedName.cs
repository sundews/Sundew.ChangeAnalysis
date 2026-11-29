// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImportedName.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// What a using directive of a source file makes known by another name or without a name:
/// <c>using static Shop.Limits;</c> lets the members of <c>Limits</c> be written on their own, and <c>using L = Shop.Limits;</c> lets <c>Limits</c> be written as <c>L</c>.
/// </summary>
/// <param name="Name">The last name of what the directive names, such as <c>Limits</c>.</param>
/// <param name="Alias">The name the directive gives it, or <c>null</c> when it gives none.</param>
/// <param name="IsStatic">A value indicating whether the directive imports the static members of the type it names.</param>
/// <param name="IsGlobal">A value indicating whether the directive applies to all the files of the project.</param>
internal sealed record ImportedName(string Name, string? Alias, bool IsStatic, bool IsGlobal);
