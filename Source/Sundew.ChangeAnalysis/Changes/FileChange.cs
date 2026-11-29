// --------------------------------------------------------------------------------------------------------------------
// <copyright file="FileChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// The change of a file between two versions of a code base.
/// A change carries the text of the file before and after it, because the analysis compares the declarations of the two and not their lines:
/// a change of whitespace, comments or formatting changes no declaration.
/// </summary>
public partial union FileChange(AddedFile, ModifiedFile, DeletedFile, RenamedFile)
{
    /// <summary>
    /// Gets the full path of the file: where it is after the change, and where it was when the change deleted it.
    /// </summary>
    public string Path => this switch
    {
        AddedFile addedFile => addedFile.Path,
        ModifiedFile modifiedFile => modifiedFile.Path,
        DeletedFile deletedFile => deletedFile.Path,
        RenamedFile renamedFile => renamedFile.Path,
    };
}
