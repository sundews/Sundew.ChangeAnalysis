// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeUnit.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Immutable;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// A target framework of a project as a design-time build gives it: the arguments that a build passes to the compiler, which the compiler is not run with.
/// </summary>
/// <param name="ProjectFilePath">The full path of the project file.</param>
/// <param name="ProjectDirectory">The directory of the project, which relative paths of the arguments are relative to.</param>
/// <param name="TargetFramework">The target framework, as the project names it.</param>
/// <param name="AssemblyName">The name of the assembly.</param>
/// <param name="TargetPath">The full path of the assembly that a build writes, which other projects reference when it writes no reference assembly, and analyzers of other projects are loaded from.</param>
/// <param name="TargetRefPath">The full path of the reference assembly that a build writes, which other projects reference, or <c>null</c> when it writes none.</param>
/// <param name="CommandLineArguments">The arguments of the compiler.</param>
public sealed record DesignTimeUnit(string ProjectFilePath, string ProjectDirectory, string TargetFramework, string AssemblyName, string TargetPath, string? TargetRefPath, ValueArray<string> CommandLineArguments)
{
    /// <summary>
    /// The language of a C# project, as MSBuild names it.
    /// </summary>
    public const string CSharp = "C#";

    /// <summary>
    /// Gets the language of the project, as MSBuild names it, such as C#, VB or F#. Only a C# project is compiled: one of another language has no compiler arguments,
    /// and neither has a project that compiles nothing.
    /// </summary>
    public string Language { get; init; } = CSharp;

    /// <summary>
    /// Gets the full paths of the projects that the project references for the framework, with those that it references as analyzers.
    /// </summary>
    public ValueArray<string> ProjectReferences { get; init; } = ValueArray<string>.Empty;

    /// <summary>
    /// Gets the versions of the packages that the project references for the framework, by their ids, as a restore reads them.
    /// </summary>
    public ImmutableDictionary<string, string> PackageReferences { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets what the markup compiler of WPF reported when it failed on the XAML of the project, which does not fail a design-time build: the arguments then lack sources that it generates.
    /// </summary>
    public ValueArray<string> MarkupErrors { get; init; } = ValueArray<string>.Empty;

    /// <summary>
    /// Gets the assembly version of the compiler that a build of the project runs, which is that of the SDK or of a package, or <c>null</c> when it is not known.
    /// That compiler does not run a source generator that was built for a newer one.
    /// </summary>
    public Version? CompilerVersion { get; init; }

    /// <summary>
    /// Gives the project and the framework.
    /// </summary>
    /// <returns>The name of the project file and the framework.</returns>
    public override string ToString()
    {
        return $"{System.IO.Path.GetFileName(this.ProjectFilePath)} ({this.TargetFramework})";
    }
}
