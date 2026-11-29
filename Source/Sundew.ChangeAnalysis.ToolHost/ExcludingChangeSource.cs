// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ExcludingChangeSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Changes;

/// <summary>
/// Leaves files out of the changes of another change source, such as the result file of an earlier run of the tool, which is not a change of the code.
/// </summary>
internal sealed class ExcludingChangeSource : IChangeSource
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly IChangeSource changeSource;
    private readonly HashSet<string> excludedPaths;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExcludingChangeSource"/> class.
    /// </summary>
    /// <param name="changeSource">The change source.</param>
    /// <param name="excludedPaths">The paths of the files that are left out.</param>
    public ExcludingChangeSource(IChangeSource changeSource, IEnumerable<string> excludedPaths)
    {
        this.changeSource = changeSource;
        this.excludedPaths = new HashSet<string>(excludedPaths.Select(Path.GetFullPath), PathComparer);
    }

    /// <inheritdoc/>
    public async ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default)
    {
        var result = await this.changeSource.GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!result.TryGet(out var changeSet, out _) || this.excludedPaths.Count == 0)
        {
            return result;
        }

        return R.Success(changeSet with { FileChanges = changeSet.FileChanges.Where(x => !this.excludedPaths.Contains(x.Path)).ToValueArray() });
    }
}
