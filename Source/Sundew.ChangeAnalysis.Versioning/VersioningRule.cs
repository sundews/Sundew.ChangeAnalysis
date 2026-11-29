// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersioningRule.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// A rule that gives a kind of change its level. The rules are listed in <see cref="VersioningRules"/>.
/// </summary>
/// <param name="Id">The id of the rule, such as MA18.</param>
/// <param name="Level">The level of a change that the rule matches.</param>
/// <param name="Title">The changes that the rule matches.</param>
/// <param name="Breaks">The ways a change that the rule matches can break a consumer, which is what makes it a major change.</param>
public sealed record VersioningRule(string Id, ChangeLevel Level, string Title, Breaks Breaks = Breaks.None);
