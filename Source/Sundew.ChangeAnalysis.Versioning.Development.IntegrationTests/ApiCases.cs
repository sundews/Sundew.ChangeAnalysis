// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiCases.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The cases of all fixtures, for the tests that look at them together.
/// </summary>
internal static class ApiCases
{
    public static IReadOnlyList<ApiCase> All { get; } = TypeRulesFixture.GetCases()
        .Concat(MemberRulesFixture.GetCases())
        .Concat(SignatureRulesFixture.GetCases())
        .Concat(GenericsAndNullabilityRulesFixture.GetCases())
        .Concat(AttributeRulesFixture.GetCases())
        .Concat(SameApiFixture.GetCases())
        .Select(x => x())
        .ToList();
}
