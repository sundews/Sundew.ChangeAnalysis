// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IChangeSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;

/// <summary>
/// Interface for implementing a source of changes, which typically is a source control system.
/// It is what keeps the impact analysis independent of where the changes come from.
/// </summary>
public interface IChangeSource
{
    /// <summary>
    /// Gets the changes.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes, or the reason they could not be determined.</returns>
    ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default);
}
