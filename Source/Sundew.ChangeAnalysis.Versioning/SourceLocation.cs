// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceLocation.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// Where a finding is in the sources: a file of the repository and a line in it.
/// </summary>
/// <param name="Path">The path of the file, relative to the root of the repository and with <c>/</c> between its parts.</param>
/// <param name="Line">The line, counted from one, or zero when the finding is about the file as a whole.</param>
/// <param name="IsBeforeChange">A value indicating whether the line is one of the file before the change, as it is for what a change removed.</param>
public sealed record SourceLocation(string Path, int Line, bool IsBeforeChange = false)
{
    /// <summary>
    /// Gives the location the way a build gives the location of a warning: the path followed by the line in parentheses, when there is a line.
    /// </summary>
    /// <returns>The location.</returns>
    public override string ToString()
    {
        return this.Line > 0 ? $"{this.Path}({this.Line})" : this.Path;
    }
}
