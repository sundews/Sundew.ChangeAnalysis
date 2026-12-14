// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageDebugInformation.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Frameworks;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// The debug information of an assembly that a package runs with, from <c>lib/</c> or, for a .NET tool, <c>tools/</c>: which source files it was compiled from, and how they were parsed.
/// It is what relates the changes of source files to the packages that ship them.
/// </summary>
/// <param name="AssemblyPath">The path of the assembly in the package, such as <c>lib/net10.0/Sundew.Base.dll</c>.</param>
/// <param name="Framework">The framework of the assembly.</param>
/// <param name="DebugInformation">The debug information, with the paths of the source files as the build wrote them.</param>
public sealed record PackageDebugInformation(string AssemblyPath, NuGetFramework Framework, DebugInformation DebugInformation)
{
    /// <summary>
    /// Gets what the debug information records about how the compiler was run, with which the assembly can be compiled again from its sources.
    /// </summary>
    public CompilationInputs CompilationInputs { get; init; } = CompilationInputs.None;

    /// <summary>
    /// Gets a value indicating whether the assembly is one that a .NET tool runs with, in <c>tools/</c>, whose public API is no contract of the package.
    /// </summary>
    public bool IsTool { get; init; }

    /// <summary>
    /// Gets a value indicating whether the assembly is the one that a command of a .NET tool runs, as <c>DotnetToolSettings.xml</c> names it, or one of a tool without such a file,
    /// as opposed to an assembly that the tool brings along, such as one of a library of the repository that the tool references.
    /// </summary>
    public bool IsToolEntryPoint { get; init; }

    /// <summary>
    /// Gets the full path of the project file of the assembly, when it is known, such as for a package that was made from the evaluation of its project, or <c>null</c> to find it by the name of the assembly.
    /// </summary>
    public string? ProjectFilePath { get; init; }

    /// <summary>
    /// Gets a value indicating whether the build writes a documentation file for the assembly that the package packs, as the project tells.
    /// It is only known for a package that was made from the evaluation of its project, whose documentation file the build has not written yet.
    /// </summary>
    public bool HasDocumentationFile { get; init; }

    /// <summary>
    /// Gets the name of the file of the assembly.
    /// </summary>
    public string FileName => System.IO.Path.GetFileName(this.AssemblyPath);

    /// <summary>
    /// Gets the name of the assembly.
    /// </summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(this.AssemblyPath);
}
