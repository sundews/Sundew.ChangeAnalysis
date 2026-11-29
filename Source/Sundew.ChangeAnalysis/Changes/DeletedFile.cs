// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeletedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// A file that was deleted.
/// </summary>
/// <param name="Path">The full path the file had.</param>
/// <param name="OldText">The text of the file before it was deleted, or <c>null</c> when it is not known, in which case the change cannot be analyzed.</param>
public sealed record DeletedFile(string Path, string? OldText);
