// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolResult.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;

/// <summary>
/// What a run of a process gave.
/// </summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">What the process wrote to the standard output.</param>
/// <param name="Error">What the process wrote to the standard error.</param>
public sealed record ToolResult(int ExitCode, string Output, string Error)
{
    /// <summary>
    /// Gets the lines of the standard output that are not empty.
    /// </summary>
    public string[] OutputLines => this.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
}
