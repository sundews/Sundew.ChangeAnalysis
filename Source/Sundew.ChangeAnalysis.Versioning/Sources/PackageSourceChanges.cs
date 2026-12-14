// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageSourceChanges.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The changes of the sources of a package.
/// </summary>
/// <param name="PackageId">The id of the package.</param>
/// <param name="Changes">The changes, ordered by the paths of their files and then as the files have them.</param>
/// <param name="Notes">What the comparison could not look at, such as an assembly without debug information or a project file.</param>
/// <param name="IsAddedSinceBase">A value indicating whether every assembly of the package was added since the base, which is how a package that the base did not have looks:
/// its project is not from the base, see <see cref="HasProjectFromBase"/>, or, for an assembly whose project is not found, every source file that its debug information names was added.</param>
public sealed record PackageSourceChanges(string PackageId, ValueArray<SourceChange> Changes, ValueArray<string> Notes, bool IsAddedSinceBase)
{
    /// <summary>
    /// Gets the full paths of the project files of the assemblies of the package that were found: the one with the name of the package first, which is the one that packs it, and then the others by their paths.
    /// </summary>
    public ValueArray<string> ProjectFilePaths { get; init; } = ValueArray<string>.Empty;

    /// <summary>
    /// Gets a value indicating whether a project of the package was there at the base: its project file is found, and it was not added since,
    /// or a file in its directory was there at the base or came from a file that was, as for a project that was moved.
    /// A package whose project was there can have been released, so not finding a release of it is not taken to mean that it is new.
    /// </summary>
    public bool HasProjectFromBase { get; init; }

    /// <summary>
    /// Gets the names of the assemblies of a .NET tool of the package whose debug information names sources in the repository, so the changes of the sources tell what changed in them.
    /// See <see cref="Packaging.PackageComparisonOptions.ToolAssembliesWithComparedSources"/>.
    /// </summary>
    public ValueArray<string> ToolAssembliesWithSources { get; init; } = ValueArray<string>.Empty;

    /// <summary>
    /// Gets the level of the changes, which is the highest level among them.
    /// </summary>
    public ChangeLevel Level => this.Changes.Select(x => x.Level).DefaultIfEmpty(ChangeLevel.None).Max();
}
