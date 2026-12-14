// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EvaluatedFramework.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Immutable;
using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// A project as MSBuild evaluated it for one of its target frameworks: the properties and the items that a build for the framework compiles and packs with.
/// </summary>
/// <param name="TargetFramework">The target framework as the project names it, such as <c>net10.0</c>.</param>
/// <param name="Properties">The properties by their names, which MSBuild compares without case.</param>
/// <param name="Items">The items by their types, which MSBuild compares without case.</param>
public sealed record EvaluatedFramework(string TargetFramework, ImmutableDictionary<string, string> Properties, ImmutableDictionary<string, ValueArray<EvaluatedItem>> Items)
{
    /// <summary>
    /// Gets the framework.
    /// </summary>
    public NuGetFramework Framework => NuGetFramework.Parse(this.TargetFramework);

    /// <summary>
    /// Gets a value indicating whether the packages that the framework prunes are known: the target of the SDK that tells them ran for the framework.
    /// </summary>
    public bool IsPruningKnown { get; init; } = true;

    /// <summary>
    /// Gets a property.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <returns>The value, or <c>null</c> when it is empty.</returns>
    public string? GetProperty(string name)
    {
        return this.Properties.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>
    /// Gets a value indicating whether a property is <c>true</c>, as MSBuild reads a condition.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <returns><c>true</c> when the value is <c>true</c>.</returns>
    public bool IsTrue(string name)
    {
        return string.Equals(this.GetProperty(name), bool.TrueString, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets the items of a type.
    /// </summary>
    /// <param name="type">The type of the items, such as <c>Compile</c>.</param>
    /// <returns>The items, in the order of the project.</returns>
    public ValueArray<EvaluatedItem> GetItems(string type)
    {
        return this.Items.TryGetValue(type, out var items) ? items : ValueArray<EvaluatedItem>.Empty;
    }
}
