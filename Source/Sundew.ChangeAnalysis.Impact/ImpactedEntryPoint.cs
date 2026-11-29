// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactedEntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// An entry point that is impacted by the changes, and why.
/// </summary>
/// <param name="EntryPoint">The entry point.</param>
/// <param name="Path">A shortest path from the entry point to a symbol that is affected by a change. It starts with the symbol of the entry point and ends with the affected symbol.</param>
public sealed record ImpactedEntryPoint(EntryPoint EntryPoint, ValueArray<ImpactStep> Path);
