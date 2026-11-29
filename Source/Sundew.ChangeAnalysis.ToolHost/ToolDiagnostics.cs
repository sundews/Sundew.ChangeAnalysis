// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolDiagnostics.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using System.IO;

/// <summary>
/// Writes the errors and warnings of a tool to the standard error, in the format that a build recognizes as its own errors and warnings,
/// so that a build that runs the tool reports them as its own.
/// </summary>
/// <param name="origin">What the messages are from, such as the name of the tool.</param>
/// <param name="writer">The writer of the standard error.</param>
internal sealed class ToolDiagnostics(string origin, TextWriter writer)
{
    /// <summary>
    /// Writes an error.
    /// </summary>
    /// <param name="code">The code of the error.</param>
    /// <param name="message">The message.</param>
    public void WriteError(string code, string message)
    {
        writer.WriteLine($"{origin} : error {code}: {message}");
    }

    /// <summary>
    /// Writes a warning.
    /// </summary>
    /// <param name="code">The code of the warning.</param>
    /// <param name="message">The message.</param>
    public void WriteWarning(string code, string message)
    {
        writer.WriteLine($"{origin} : warning {code}: {message}");
    }
}
