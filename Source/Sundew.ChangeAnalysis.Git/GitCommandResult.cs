// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitCommandResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using System.Text;

/// <summary>
/// The result of running a git command.
/// </summary>
/// <param name="Arguments">The arguments git was run with.</param>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">What git wrote to its standard output.</param>
/// <param name="Error">What git wrote to its standard error.</param>
internal readonly record struct GitCommandResult(string Arguments, int ExitCode, byte[] Output, string Error)
{
    /// <summary>
    /// Gets the output as text.
    /// </summary>
    /// <returns>The text.</returns>
    public string GetText()
    {
        return Encoding.UTF8.GetString(this.Output);
    }

    /// <summary>
    /// Gets the error that the result is when the command failed.
    /// </summary>
    /// <returns>The error.</returns>
    public GitError ToError()
    {
        return GitError._CommandFailed(this.Arguments, this.ExitCode, this.Error.Trim());
    }
}
