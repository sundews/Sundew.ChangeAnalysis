// --------------------------------------------------------------------------------------------------------------------
// <copyright file="QualifiedIdentifier.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A name as a source file uses it: on its own, or qualified with what declares it.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Qualifier">The last name of what the name is qualified with, such as <c>Limits</c> in <c>Shop.Limits.Maximum</c>.
/// It is <c>null</c> for a name that is written on its own, and empty when the name is qualified with something that is no name, such as the result of a call.</param>
internal readonly record struct QualifiedIdentifier(string Name, string? Qualifier);
