// --------------------------------------------------------------------------------------------------------------------
// <copyright file="FileSourceTextProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis;

using System;
using System.IO;

/// <summary>
/// Reads the source files of a code base from the file system, which has them as they were built when nothing changed since the build.
/// </summary>
public sealed class FileSourceTextProvider : ISourceTextProvider
{
    /// <summary>
    /// Gets the provider.
    /// </summary>
    public static FileSourceTextProvider Instance { get; } = new();

    /// <summary>
    /// Gets the text of the specified source file.
    /// </summary>
    /// <param name="filePath">The full path of the file.</param>
    /// <returns>The text, or <c>null</c> when the file does not exist or cannot be read.</returns>
    public string? GetText(string filePath)
    {
        try
        {
            return File.Exists(filePath) ? File.ReadAllText(filePath) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
