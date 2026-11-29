// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ComparisonContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;

/// <summary>
/// What a comparison of two assemblies shares between its parts: the options and the differences that were found so far.
/// </summary>
internal sealed class ComparisonContext
{
    private readonly List<ApiDifference> differences = new();

    public ComparisonContext(ApiComparisonOptions options, CancellationToken cancellationToken)
    {
        this.Options = options;
        this.CancellationToken = cancellationToken;
    }

    public ApiComparisonOptions Options { get; }

    public CancellationToken CancellationToken { get; }

    public IReadOnlyList<ApiDifference> Differences => this.differences;

    /// <summary>
    /// Adds a difference.
    /// </summary>
    /// <param name="difference">The difference.</param>
    /// <param name="baseSymbol">The symbol of the base that the difference is about, or <c>null</c> when the base has no such symbol.
    /// It tells whether the difference is in API that the base marked as experimental.</param>
    public void Add(ApiDifference difference, ISymbol? baseSymbol)
    {
        this.differences.Add(baseSymbol != null && ApiAttributes.IsExperimental(baseSymbol) ? difference with { IsExperimental = true } : difference);
    }
}
