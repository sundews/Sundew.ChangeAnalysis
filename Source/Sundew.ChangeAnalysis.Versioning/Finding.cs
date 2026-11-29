// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Finding.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// A difference of the public API together with the rule that it falls under.
/// </summary>
/// <param name="Rule">The rule, which gives the level of the difference.</param>
/// <param name="Difference">The difference.</param>
public sealed record Finding(VersioningRule Rule, ApiDifference Difference)
{
    /// <summary>
    /// Gets the level of the difference.
    /// </summary>
    public ChangeLevel Level => this.Rule.Level;

    /// <summary>
    /// Gets the id of the symbol that the difference is about. It is the documentation comment id of a type or member, such as <c>M:Shop.Order.Total(System.Int32)</c>.
    /// A parameter is its member followed by the name of the parameter in square brackets, a type parameter its type or method followed by its name in angle brackets,
    /// and an assembly is <c>A:</c> followed by its name.
    /// </summary>
    public string SymbolId => ApiNames.GetId(this.Difference.Symbol);

    /// <summary>
    /// Gets the message that describes the difference.
    /// </summary>
    public string Message => this.Difference.Message;
}
