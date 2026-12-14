// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EvaluatedItem.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Immutable;

/// <summary>
/// An item of a project as MSBuild evaluated it, such as a <c>PackageReference</c>.
/// </summary>
/// <param name="Identity">What the item includes, such as the id of a package or the path of a file.</param>
/// <param name="Metadata">The metadata of the item by their names, which MSBuild compares without case, including the well-known ones such as <c>FullPath</c>.</param>
public sealed record EvaluatedItem(string Identity, ImmutableDictionary<string, string> Metadata)
{
    /// <summary>
    /// Gets the full path of the file of the item, for an item that is a file.
    /// </summary>
    public string FullPath => this.GetMetadata("FullPath") ?? this.Identity;

    /// <summary>
    /// Gets a metadata value.
    /// </summary>
    /// <param name="name">The name of the metadata.</param>
    /// <returns>The value, or <c>null</c> when the item has none or it is empty.</returns>
    public string? GetMetadata(string name)
    {
        return this.Metadata.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>
    /// Gets a value indicating whether a metadata value is <c>true</c>, as MSBuild reads a condition.
    /// </summary>
    /// <param name="name">The name of the metadata.</param>
    /// <returns><c>true</c> when the value is <c>true</c>.</returns>
    public bool IsTrue(string name)
    {
        return string.Equals(this.GetMetadata(name), bool.TrueString, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets a value indicating whether a metadata value is <c>false</c>, as MSBuild reads a condition.
    /// </summary>
    /// <param name="name">The name of the metadata.</param>
    /// <returns><c>true</c> when the value is <c>false</c>.</returns>
    public bool IsFalse(string name)
    {
        return string.Equals(this.GetMetadata(name), bool.FalseString, StringComparison.OrdinalIgnoreCase);
    }
}
