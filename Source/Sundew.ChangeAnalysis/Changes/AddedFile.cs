// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AddedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// A file that was added.
/// </summary>
/// <param name="Path">The full path of the file.</param>
/// <param name="Text">The text of the file after the change, or <c>null</c> when it is the text the file has in the code base that is analyzed.</param>
public sealed record AddedFile(string Path, string? Text = null);
