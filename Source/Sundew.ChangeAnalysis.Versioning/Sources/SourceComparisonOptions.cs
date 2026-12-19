// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceComparisonOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// The options of comparing the changes of sources.
/// </summary>
/// <param name="RepositoryPath">The root directory of the repository that the changes are in and that the packages were built from.</param>
public sealed record SourceComparisonOptions(string RepositoryPath)
{
    /// <summary>
    /// Gets the directories that the build wrote other paths for in the debug information of the assemblies,
    /// or <c>null</c> for the repository written as <c>/_/</c>, which is what a build on a build server writes.
    /// </summary>
    public IReadOnlyList<SourceRoot>? SourceRoots { get; init; }

    /// <summary>
    /// Gets a value indicating whether the packages are compared with packages of the base, which show what a project file changes in their frameworks, dependencies and files.
    /// It is <c>false</c> when they are compared with their sources at the base, see <see cref="SourceBaseComparer"/>.
    /// </summary>
    public bool ComparesPackages { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the public API of the packages is compared, which tells what a change of a declaration does to it.
    /// It is <c>false</c> for packages without assemblies, such as packages that were made from the evaluation of their projects without compiling them, see <see cref="Packaging.Package.Api"/>:
    /// a changed declaration is then still a patch change, and the messages say that the public API is not compared.
    /// A change of only documentation comments of an assembly whose build writes a documentation file is then a change of the files of the package (PA07), as the documentation file that a build packs would tell.
    /// </summary>
    public bool ComparesApi { get; init; } = true;

    /// <summary>
    /// Gets the ids of the packages whose public API is not compared, when <see cref="ComparesApi"/> is <c>true</c> for the others, such as packages whose assemblies could not be compiled from their projects.
    /// </summary>
    public IReadOnlySet<string> PackagesWithoutApi { get; init; } = new HashSet<string>();

    /// <summary>
    /// Gets a value indicating whether the documentation files of the packages are compared, which they are not for packages that were made from the evaluation of their projects before a build,
    /// whose documentation files the build has not written: a change of only documentation comments of an assembly whose build writes one is then a change of the files of the package (PA07).
    /// </summary>
    public bool ComparesDocumentationFiles { get; init; } = true;
}
