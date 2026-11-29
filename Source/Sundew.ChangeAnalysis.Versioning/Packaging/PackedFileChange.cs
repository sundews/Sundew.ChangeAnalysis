// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackedFileChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// How a file of a package changed.
/// </summary>
public enum PackedFileChange
{
    /// <summary>
    /// The file was added.
    /// </summary>
    Added,

    /// <summary>
    /// The file was removed.
    /// </summary>
    Removed,

    /// <summary>
    /// The content of the file changed.
    /// </summary>
    Changed,
}
