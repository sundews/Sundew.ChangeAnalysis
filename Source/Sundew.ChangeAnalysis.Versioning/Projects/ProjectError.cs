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

    /// <summary>
    /// The project was not restored, so its compiler arguments are not known: a design-time build needs what a restore writes.
    /// </summary>
    /// <param name="ProjectFilePath">The path of the project file.</param>
    /// <param name="AssetsFilePath">The path of the assets file that a restore writes, or <c>null</c> when the project does not tell it.</param>
    public sealed partial record NotRestored(string ProjectFilePath, string? AssetsFilePath)
        : ProjectError($"The project '{ProjectFilePath}' is not restored: {(AssetsFilePath == null ? "it has no assets file" : $"'{AssetsFilePath}' does not exist")}.");

    /// <summary>
    /// The project was restored with another version of a package than it references now.
    /// </summary>
    /// <param name="ProjectFilePath">The path of the project file.</param>
    /// <param name="TargetFramework">The target framework.</param>
    /// <param name="PackageId">The id of the package.</param>
    /// <param name="Expected">The version that the project references.</param>
    /// <param name="Found">The version that the assets file has, or <c>null</c> when it does not have the package.</param>
    public sealed partial record StaleRestore(string ProjectFilePath, string TargetFramework, string PackageId, string Expected, string? Found)
        : ProjectError($"The restore of the project '{ProjectFilePath}' is out of date: {TargetFramework} references {PackageId} {Expected}, and the assets file has {(Found == null ? "no such package" : Found)}.");

    /// <summary>
    /// The design-time build of a target framework of a project failed, which a build of it would as well.
    /// </summary>
    /// <param name="ProjectFilePath">The path of the project file.</param>
    /// <param name="TargetFramework">The target framework, or <c>null</c> for the project as a whole.</param>
    /// <param name="Errors">The errors of MSBuild.</param>
    public sealed partial record DesignTimeBuildFailed(string ProjectFilePath, string? TargetFramework, string Errors)
        : ProjectError($"MSBuild could not build the project '{ProjectFilePath}'{(TargetFramework == null ? string.Empty : $" for {TargetFramework}")} for its compiler arguments: {Errors.Trim()}");

    /// <summary>
    /// The SDK that the directory of the projects chooses could not be found.
    /// </summary>
    /// <param name="Directory">The directory.</param>
    /// <param name="Output">What the .NET SDK wrote.</param>
    public sealed partial record SdkNotFound(string Directory, string Output) : ProjectError($"The .NET SDK that '{Directory}' chooses could not be found: {Output.Trim()}");

    /// <summary>
    /// The SDK that the directory of the projects chooses is too old for the prediction.
    /// </summary>
    /// <param name="Directory">The directory.</param>
    /// <param name="Version">The version of the SDK.</param>
    /// <param name="Reason">Why.</param>
    public sealed partial record SdkNotSupported(string Directory, string Version, string Reason) : ProjectError($"The .NET SDK {Version} that '{Directory}' chooses cannot predict the bump: {Reason}.");

    /// <summary>
    /// The build host, which runs MSBuild for sva, could not start or ended before it answered.
    /// </summary>
    /// <param name="ExitCode">The exit code of the host, or <c>null</c> when it did not end.</param>
    /// <param name="Output">What it wrote to its standard error, or why it failed.</param>
    public sealed partial record BuildHostFailed(int? ExitCode, string Output)
        : ProjectError($"The build host that runs MSBuild failed{(ExitCode == null ? string.Empty : $" with the exit code {ExitCode}")}: {Output.Trim()}");
}
