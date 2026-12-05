// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAllMatch.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;

/// <summary>
/// A rule that a change matched, which makes every test impacted.
/// </summary>
/// <param name="Rule">The rule.</param>
/// <param name="Subject">What matched it: the path of a changed file relative to the root of the repository, or the qualified name of a changed declaration.</param>
internal sealed record ImpactAllMatch(ImpactAllRule Rule, string Subject)
{
    /// <summary>
    /// Gets the name of the project that a project rule matched, or <c>null</c> for the other rules.
    /// </summary>
    public string? Project { get; init; }

    /// <summary>
    /// Describes why every test is impacted.
    /// </summary>
    /// <returns>The description.</returns>
    public string Describe()
    {
        var origin = this.Rule.Origin == ImpactAllConfiguration.FileName ? $"of {ImpactAllConfiguration.FileName}" : "given with --impact-all";
        return this.Rule.Kind switch
        {
            ImpactAllRuleKind.Path => $"{this.Subject} matches the path rule '{this.Rule.Pattern}' {origin}",
            ImpactAllRuleKind.Project when this.Project != null && (this.Rule.Pattern.Contains('*', StringComparison.Ordinal) || this.Rule.Pattern.Contains('?', StringComparison.Ordinal))
                => $"{this.Subject} is a change of the project '{this.Project}', which the project rule '{this.Rule.Pattern}' {origin} matches",
            ImpactAllRuleKind.Project => $"{this.Subject} is a change of the project '{this.Rule.Pattern}', which a rule {origin} names",
            ImpactAllRuleKind.Namespace => $"{this.Subject} changed, which the namespace rule '{this.Rule.Pattern}' {origin} matches",
            _ => $"{this.Subject} is a change that the analysis cannot relate to declarations, which the rule '{ImpactAllRule.Unanalyzed}' {origin} makes impact everything",
        };
    }
}
