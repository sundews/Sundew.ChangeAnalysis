// --------------------------------------------------------------------------------------------------------------------
// <copyright file="FilesChangeSourcePlugin.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

[assembly: Sundew.ChangeAnalysis.Plugins.ChangeSourcePlugin(
    Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin.FilesChangeSourcePlugin.PluginScheme,
    typeof(Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin.FilesChangeSourcePlugin))]

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin;

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Plugins;

/// <summary>
/// A change source that is given the changed files: <c>--since files#Shop/Rates.cs,Shop/PriceCalculator.cs</c>, relative to the repository.
/// Everything a file declares counts as changed.
/// </summary>
public sealed class FilesChangeSourcePlugin : IChangeSourcePlugin
{
    public const string PluginScheme = "files";

    public FilesChangeSourcePlugin()
    {
        CreationLog.Write(nameof(FilesChangeSourcePlugin));
    }

    public string? GetRootDirectory(string path)
    {
        return null;
    }

    public R<IChangeSource, string> Create(string value, string path)
    {
        var directory = Path.GetFullPath(path);
        var fileChanges = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => (FileChange)new ModifiedFile(Path.GetFullPath(Path.Combine(directory, x)), null))
            .ToArray();
        IChangeSource changeSource = new FileChangeSource(new ChangeSet(fileChanges));
        return R.Success(changeSource);
    }

    private sealed class FileChangeSource(ChangeSet changeSet) : IChangeSource
    {
        public ValueTask<R<ChangeSet, ChangeSourceError>> GetChangesAsync(CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult<R<ChangeSet, ChangeSourceError>>(R.Success(changeSet));
        }
    }
}
