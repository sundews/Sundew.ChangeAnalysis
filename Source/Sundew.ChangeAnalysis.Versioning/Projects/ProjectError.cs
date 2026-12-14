// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectError.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;

/// <summary>
/// The reasons projects could not be found or evaluated.
/// </summary>
/// <param name="Message">The message that describes the error.</param>
public closed partial record ProjectError(string Message)
{
    /// <summary>
    /// The path is neither a solution, a project file nor a folder.
    /// </summary>
    /// <param name="Path">The path.</param>
    public sealed partial record NotFound(string Path) : ProjectError($"'{Path}' is neither a solution (.slnx or .sln), a project file (.csproj, .fsproj or .vbproj) nor a folder.");

    /// <summary>
    /// The solution could not be read.
    /// </summary>
    /// <param name="Path">The path of the solution.</param>
    /// <param name="Reason">Why it could not be read.</param>
    public sealed partial record InvalidSolution(string Path, string Reason) : ProjectError($"The solution '{Path}' could not be read: {Reason}");

    /// <summary>
    /// The .NET SDK could not be started.
    /// </summary>
    /// <param name="Executable">The executable that was tried.</param>
    public sealed partial record DotnetNotFound(string Executable) : ProjectError($"The .NET SDK could not be started as '{Executable}', so the projects cannot be evaluated.");

    /// <summary>
    /// MSBuild could not evaluate a project.
    /// </summary>
    /// <param name="ProjectFilePath">The path of the project file.</param>
    /// <param name="TargetFramework">The target framework that the project was evaluated for, or <c>null</c> for the project as a whole.</param>
    /// <param name="ExitCode">The exit code of MSBuild.</param>
    /// <param name="Output">What MSBuild wrote.</param>
    public sealed partial record EvaluationFailed(string ProjectFilePath, string? TargetFramework, int ExitCode, string Output)
        : ProjectError($"MSBuild could not evaluate the project '{ProjectFilePath}'{(TargetFramework == null ? string.Empty : $" for {TargetFramework}")} (exit code {ExitCode}): {Output.Trim()}");

    /// <summary>
    /// The evaluation of a project took longer than it may.
    /// </summary>
    /// <param name="ProjectFilePath">The path of the project file.</param>
    /// <param name="Timeout">How long it may take.</param>
    public sealed partial record EvaluationTimedOut(string ProjectFilePath, TimeSpan Timeout) : ProjectError($"MSBuild did not evaluate the project '{ProjectFilePath}' within {Timeout.TotalSeconds:0} seconds.");
}
