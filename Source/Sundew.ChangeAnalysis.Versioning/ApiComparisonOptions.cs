// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiComparisonOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// The options of an <see cref="ApiComparer"/>.
/// </summary>
public sealed record ApiComparisonOptions
{
    /// <summary>
    /// The full name of the attribute of Sundew.DiscriminatedUnions that marks a type or enum whose cases are handled exhaustively.
    /// </summary>
    public const string DiscriminatedUnionAttribute = "Sundew.DiscriminatedUnions.DiscriminatedUnion";

    /// <summary>
    /// Gets the default options.
    /// </summary>
    public static ApiComparisonOptions Default { get; } = new();

    /// <summary>
    /// Gets the full names of the attributes that mark a type or enum as exhaustive: consumers are expected to handle all of its cases,
    /// so that a case that is added breaks them. By default that is <see cref="DiscriminatedUnionAttribute"/>.
    /// The cases of a type are the types that derive from it or implement it, and the cases of an enum are its members.
    /// </summary>
    public ValueArray<string> ExhaustiveAttributes { get; init; } = new[] { DiscriminatedUnionAttribute };
}
