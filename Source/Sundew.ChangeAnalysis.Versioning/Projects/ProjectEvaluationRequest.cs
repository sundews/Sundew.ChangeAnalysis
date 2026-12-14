// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectEvaluationRequest.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System.Collections.Immutable;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// What MSBuild is asked to evaluate a project for: the properties and items to give, and the global properties to evaluate it with.
/// </summary>
/// <param name="ProjectFilePath">The full path of the project file.</param>
/// <param name="Properties">The names of the properties.</param>
/// <param name="Items">The types of the items.</param>
/// <param name="GlobalProperties">The global properties, such as the configuration and the target framework.</param>
public sealed record ProjectEvaluationRequest(string ProjectFilePath, ValueArray<string> Properties, ValueArray<string> Items, ImmutableSortedDictionary<string, string> GlobalProperties)
{
    /// <summary>
    /// Gets the targets that are run before the properties and items are given, which only read what the SDK knows, such as the packages that a framework prunes, or none for an evaluation alone.
    /// </summary>
    public ValueArray<string> Targets { get; init; } = ValueArray<string>.Empty;
}
