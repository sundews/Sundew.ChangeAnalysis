// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeBaseIndex.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// The code base an impact analysis runs on, as the indexes of its projects: what was read from the assembly that each project was compiled to.
/// With it an analysis needs no compilation of the code base.
/// </summary>
/// <param name="Projects">The indexes of the projects, as they are after the changes that are analyzed.
/// A project that is built for several target frameworks has an index for each of them.</param>
public sealed record CodeBaseIndex(ValueArray<ProjectIndex> Projects)
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CodeBaseIndex"/> class.
    /// </summary>
    /// <param name="projects">The indexes of the projects.</param>
    public CodeBaseIndex(params ProjectIndex[] projects)
        : this(projects.ToValueArray())
    {
    }

    /// <summary>
    /// Gets what reads the source files of the code base. An index that was read from an assembly does not say what the files of its project declare,
    /// so the analysis reads the files it has to know that of. By default they are read from the file system.
    /// </summary>
    public ISourceTextProvider SourceTexts { get; init; } = FileSourceTextProvider.Instance;
}
