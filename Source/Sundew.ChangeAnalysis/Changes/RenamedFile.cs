// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RenamedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// A file that was renamed or moved, and whose content may have been modified as well.
/// </summary>
/// <param name="OldPath">The full path the file had before the change.</param>
/// <param name="Path">The full path of the file after the change.</param>
/// <param name="OldText">The text of the file before the change, or <c>null</c> when it is not known, in which case everything the file declares is considered changed.</param>
/// <param name="Text">The text of the file after the change, or <c>null</c> when it is the text the file has in the code base that is analyzed.</param>
public sealed record RenamedFile(string OldPath, string Path, string? OldText, string? Text = null);
