// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAllRule.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using Sundew.Base;

/// <summary>
/// A rule that makes every test impacted when a change matches it, given in the <c>.sia.json</c> file of the repository or with <c>--impact-all</c>.
/// </summary>
/// <param name="Kind">What the rule matches.</param>
/// <param name="Pattern">The pattern that the rule matches, which is empty for <see cref="ImpactAllRuleKind.Unanalyzed"/>.</param>
/// <param name="Origin">Where the rule was given: the <c>.sia.json</c> file or <c>--impact-all</c>.</param>
internal sealed record ImpactAllRule(ImpactAllRuleKind Kind, string Pattern, string Origin)
{
    /// <summary>
    /// The prefix of a rule for paths, such as <c>path:global.json</c>.
    /// </summary>
    public const string PathPrefix = "path:";

    /// <summary>
    /// The prefix of a rule for projects, such as <c>project:Sundew.Base.Primitives</c>.
    /// </summary>
    public const string ProjectPrefix = "project:";

    /// <summary>
    /// The prefix of a rule for namespaces, such as <c>namespace:Sundew.Base.Reflection</c>.
    /// </summary>
    public const string NamespacePrefix = "namespace:";

    /// <summary>
    /// The rule for changes that cannot be related to declarations.
    /// </summary>
    public const string Unanalyzed = "unanalyzed";

    /// <summary>
    /// Parses a rule of the command line: <c>path:</c>, <c>project:</c> or <c>namespace:</c> and a pattern, or <c>unanalyzed</c>.
    /// </summary>
    /// <param name="text">The text of the rule.</param>
    /// <param name="origin">Where the rule was given.</param>
    /// <returns>The rule, or what is wrong with it.</returns>
    public static R<ImpactAllRule, string> Parse(string text, string origin)
    {
        if (text == Unanalyzed)
        {
            return R.Success(new ImpactAllRule(ImpactAllRuleKind.Unanalyzed, string.Empty, origin));
        }

        foreach (var (prefix, kind) in new[] { (PathPrefix, ImpactAllRuleKind.Path), (ProjectPrefix, ImpactAllRuleKind.Project), (NamespacePrefix, ImpactAllRuleKind.Namespace) })
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                var pattern = text[prefix.Length..].Trim();
                return pattern.Length == 0
                    ? R.Error($"The rule '{text}' of {origin} has no pattern after '{prefix}'.")
                    : R.Success(new ImpactAllRule(kind, pattern, origin));
            }
        }

        return R.Error($"The rule '{text}' of {origin} is not known: it is path:<glob>, project:<name or path>, namespace:<name> or {Unanalyzed}.");
    }

    /// <summary>
    /// Gives the rule as it is written on the command line.
    /// </summary>
    /// <returns>The rule.</returns>
    public override string ToString()
    {
        return this.Kind switch
        {
            ImpactAllRuleKind.Path => PathPrefix + this.Pattern,
            ImpactAllRuleKind.Project => ProjectPrefix + this.Pattern,
            ImpactAllRuleKind.Namespace => NamespacePrefix + this.Pattern,
            _ => Unanalyzed,
        };
    }
}
