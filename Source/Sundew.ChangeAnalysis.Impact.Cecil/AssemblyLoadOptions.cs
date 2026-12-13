// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyLoadOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// The options for loading a code base from its assemblies.
/// </summary>
public sealed record AssemblyLoadOptions
{
    /// <summary>
    /// Gets the default options.
    /// </summary>
    public static AssemblyLoadOptions Default { get; } = new();

    /// <summary>
    /// Gets the projects of the code base, which a build knows: the project it builds and the projects that one references.
    /// Without them the projects are the assemblies of the directory that were compiled from source files that exist, which leaves out the assemblies of packages,
    /// and the assemblies that the dependencies file of the project that was built (its <c>.deps.json</c>) names as those of projects, also when they have no debug information.
    /// A project file is the one above most of the source files of a project, and for a project without debug information the one of the repository that has its name.
    /// </summary>
    public ImmutableArray<AssemblyProject> Projects { get; init; } = ImmutableArray<AssemblyProject>.Empty;

    /// <summary>
    /// Gets the name of the assembly of the project that <see cref="Projects"/> were given for: the project that was built, which references all the others.
    /// An assembly only refers to the assemblies it uses, so without it a project that is referenced and not used is not known to be one that the project depends on,
    /// and what impacts such a project as a whole, as a change of its project file does, would not impact the project that references it.
    /// Without <see cref="Projects"/> it is also the project whose dependencies file is used, and without either the one whose dependencies file names the projects of all the other dependencies files in the directory,
    /// as the one of a project that references an application does.
    /// </summary>
    public string? RootAssemblyName { get; init; }

    /// <summary>
    /// Gets the directories that the build wrote other paths for in the debug information, see <see cref="SourceRoot"/>.
    /// They are needed for the assemblies of a build that does so, which is what <c>ContinuousIntegrationBuild</c> makes a build do.
    /// </summary>
    public ImmutableArray<SourceRoot> SourceRoots { get; init; } = ImmutableArray<SourceRoot>.Empty;

    /// <summary>
    /// Gets the projects of the directory when they were already found with <see cref="BuildOutputReader.FindProjects"/> for the same <see cref="SourceRoots"/>, so that they are not found again,
    /// or <c>null</c> to find them. It is only used without <see cref="Projects"/>.
    /// </summary>
    public BuildOutputProjects? BuildOutput { get; init; }
}
