// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ITreeSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;

/// <summary>
/// A capability that a change source can have besides its changes: it writes the files of the code base as they were at a base of its changes, such as the commit of the last release,
/// so that an analysis can read what the changes start from as a whole, such as the projects that MSBuild evaluates.
/// A change source that cannot give the files of a base does not implement it.
/// </summary>
public interface ITreeSource
{
    /// <summary>
    /// Writes the files of the code base as they were at the specified base into a directory.
    /// </summary>
    /// <param name="changeBase">The base, as the changes of the change source name it.</param>
    /// <param name="directory">The directory, which is created when it does not exist and should be empty.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of files that were written, or the reason the files could not be written.</returns>
    ValueTask<R<int, ChangeSourceError>> WriteTreeAsync(ChangeBase changeBase, string directory, CancellationToken cancellationToken = default);
}
