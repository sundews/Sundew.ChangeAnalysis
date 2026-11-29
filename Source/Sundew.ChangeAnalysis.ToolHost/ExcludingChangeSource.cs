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
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly IChangeSource changeSource;
    private readonly HashSet<string> excludedPaths;
    private readonly string[] excludedDirectories;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExcludingChangeSource"/> class.
    /// </summary>
    /// <param name="changeSource">The change source.</param>
    /// <param name="excludedPaths">The paths of the files that are left out.</param>
    /// <param name="excludedDirectories">The paths of the directories whose files are left out, such as the one the packages of a build are in.</param>
    public ExcludingChangeSource(IChangeSource changeSource, IEnumerable<string> excludedPaths, IEnumerable<string>? excludedDirectories = null)
    {
        this.changeSource = changeSource;
        this.excludedPaths = new HashSet<string>(excludedPaths.Select(Path.GetFullPath), PathComparer);

        // A root such as C:\ or / keeps its separator.
        this.excludedDirectories = (excludedDirectories ?? []).Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x))).Select(x => Path.EndsInDirectorySeparator(x) ? x : x + Path.DirectorySeparatorChar).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default)
    {
        var result = await this.changeSource.GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!result.TryGet(out var changeSet, out _) || (this.excludedPaths.Count == 0 && this.excludedDirectories.Length == 0))
        {
            return result;
        }

        return R.Success(changeSet with { FileChanges = changeSet.FileChanges.Where(x => !this.IsExcluded(x.Path)).ToValueArray() });
    }

    private bool IsExcluded(string path)
    {
        return this.excludedPaths.Contains(path) || this.excludedDirectories.Any(x => path.StartsWith(x, PathComparison));
    }
}
