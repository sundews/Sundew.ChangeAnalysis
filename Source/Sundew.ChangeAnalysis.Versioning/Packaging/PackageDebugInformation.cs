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
/// The debug information of an assembly that a package runs with: which source files it was compiled from, and how they were parsed.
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
    /// Gets the name of the file of the assembly.
    /// </summary>
    public string FileName => System.IO.Path.GetFileName(this.AssemblyPath);

    /// <summary>
    /// Gets the name of the assembly.
    /// </summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(this.AssemblyPath);
}
