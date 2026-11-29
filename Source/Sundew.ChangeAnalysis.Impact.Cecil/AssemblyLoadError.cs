// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyLoadError.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// The reasons a code base could not be loaded from its assemblies.
/// </summary>
/// <param name="Message">The message that describes the error.</param>
public closed partial record AssemblyLoadError(string Message)
{
    /// <summary>
    /// The directory does not exist.
    /// </summary>
    /// <param name="Path">The path of the directory.</param>
    public sealed partial record DirectoryNotFound(string Path) : AssemblyLoadError($"The directory '{Path}' does not exist.");

    /// <summary>
    /// The directory contains no assembly of a project: none that was compiled from source files that exist.
    /// That is the case when the projects were not built, when they were built without debug information,
    /// and when the build wrote other paths for the source files and the source roots that say which ones were not given.
    /// </summary>
    /// <param name="Path">The path of the directory.</param>
    public sealed partial record NoProjects(string Path) : AssemblyLoadError($"The directory '{Path}' contains no assembly with debug information that was compiled from source files that exist.");

    /// <summary>
    /// The assembly of a project could not be read.
    /// </summary>
    /// <param name="Path">The path of the assembly.</param>
    /// <param name="Reason">The reason.</param>
    public sealed partial record InvalidAssembly(string Path, string Reason) : AssemblyLoadError($"The assembly '{Path}' could not be read: {Reason}");
}
