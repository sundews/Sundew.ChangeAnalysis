// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeBase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// The code base an impact analysis runs on: the projects that depend on each other, as they are after the changes that are analyzed.
/// </summary>
/// <param name="Projects">The projects.</param>
public sealed record CodeBase(ValueArray<CodeProject> Projects)
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CodeBase"/> class.
    /// </summary>
    /// <param name="projects">The projects.</param>
    public CodeBase(params CodeProject[] projects)
        : this(projects.ToValueArray())
    {
    }
}
