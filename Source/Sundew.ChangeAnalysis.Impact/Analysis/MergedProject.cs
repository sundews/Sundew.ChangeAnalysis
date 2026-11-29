// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MergedProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A project whose index is part of the model of the code base: its symbols are nodes of the model.
/// </summary>
internal sealed class MergedProject
{
    private readonly int[] nodes;

    public MergedProject(ProjectSource source, int assemblyNode, int[] nodes, Dictionary<string, MergedFile> files)
    {
        this.Source = source;
        this.AssemblyNode = assemblyNode;
        this.nodes = nodes;
        this.Files = files;
    }

    /// <summary>
    /// Gets the source of the project.
    /// </summary>
    public ProjectSource Source { get; }

    /// <summary>
    /// Gets the node of the assembly of the project.
    /// </summary>
    public int AssemblyNode { get; }

    /// <summary>
    /// Gets the files of the project by their full paths.
    /// </summary>
    public Dictionary<string, MergedFile> Files { get; }

    /// <summary>
    /// Gets the node of the symbol at the specified position in the index of the project.
    /// </summary>
    /// <param name="position">The position, which can be <see cref="ProjectIndex.None"/>.</param>
    /// <returns>The node, or <see cref="CodeBaseModel.NoNode"/>.</returns>
    public int GetNode(int position)
    {
        return position == ProjectIndex.None ? CodeBaseModel.NoNode : this.nodes[position];
    }
}
