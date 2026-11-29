// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ISourceTextProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis;

/// <summary>
/// Interface for implementing how the text of the source files of a code base is read.
/// An index that was read from an assembly does not say what the files of the project declare, so an analysis reads the files it has to know that of:
/// a changed file that the change has no text for, and the files that may use a constant that changed.
/// </summary>
public interface ISourceTextProvider
{
    /// <summary>
    /// Gets the text of the specified source file as it was when the code base was built.
    /// </summary>
    /// <param name="filePath">The full path of the file.</param>
    /// <returns>The text, or <c>null</c> when the file cannot be read.</returns>
    string? GetText(string filePath);
}
