// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSet.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

using System.Linq;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The changes of files that an analysis starts from, such as the delta of one or more commits.
/// A file may occur more than once, for example once for each commit that changed it.
/// </summary>
/// <param name="FileChanges">The file changes.</param>
/// <param name="Bases">What the changes are relative to, as far as the change source knows: a base for each selection of changes that the set is made of.</param>
public sealed record ChangeSet(ValueArray<FileChange> FileChanges, ValueArray<ChangeBase> Bases)
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeSet"/> class, whose changes are relative to nothing that is known.
    /// </summary>
    /// <param name="fileChanges">The file changes.</param>
    public ChangeSet(ValueArray<FileChange> fileChanges)
        : this(fileChanges, ValueArray<ChangeBase>.Empty)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeSet"/> class, whose changes are relative to nothing that is known.
    /// </summary>
    /// <param name="fileChanges">The file changes.</param>
    public ChangeSet(params FileChange[] fileChanges)
        : this(fileChanges.ToValueArray())
    {
    }

    /// <summary>
    /// Gets a change set without changes.
    /// </summary>
    public static ChangeSet Empty { get; } = new(ValueArray<FileChange>.Empty);

    /// <summary>
    /// Creates a change set that contains the changes and the bases of this change set followed by those of the specified one.
    /// </summary>
    /// <param name="other">The other change set.</param>
    /// <returns>The merged change set.</returns>
    public ChangeSet Merge(ChangeSet other)
    {
        return new ChangeSet(this.FileChanges.Concat(other.FileChanges).ToValueArray(), this.Bases.Concat(other.Bases).ToValueArray());
    }
}
