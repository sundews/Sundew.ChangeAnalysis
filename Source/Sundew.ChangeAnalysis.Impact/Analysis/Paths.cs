// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Paths.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System;

/// <summary>
/// Compares paths the way the file system of the platform does.
/// </summary>
internal static class Paths
{
    /// <summary>
    /// The comparison of two paths.
    /// </summary>
    public static readonly StringComparison Comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// The comparer of paths.
    /// </summary>
    public static readonly StringComparer Comparer = StringComparer.FromComparison(Comparison);
}
