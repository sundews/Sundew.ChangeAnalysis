// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RunOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Immutable;

/// <summary>
/// The options that make the runner of the entry points run some of them in one run, which the <c>sia</c> tool writes to a response file, one on each line.
/// </summary>
/// <param name="Arguments">The options and their values, each one argument of the runner.</param>
/// <param name="Note">What the tool tells about the run, such as that it runs more entry points than are impacted, or <c>null</c>.</param>
public sealed record RunOptions(ImmutableArray<string> Arguments, string? Note = null);
