// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactStep.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// A step of the path that leads from an entry point to a change.
/// </summary>
/// <param name="Symbol">The symbol that is impacted.</param>
/// <param name="Cause">The reason the symbol is impacted, which tells how it leads to the symbol of the next step.</param>
public readonly record struct ImpactStep(CodeSymbol Symbol, ImpactCause Cause);
