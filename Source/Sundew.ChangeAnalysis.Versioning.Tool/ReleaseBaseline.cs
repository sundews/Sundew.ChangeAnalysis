// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ReleaseBaseline.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Finds the packages of a release: in the global packages folder, and in the NuGet sources that a restore of the projects of each package uses.
/// </summary>
internal sealed class ReleaseBaseline : IDisposable
{
    private const string NuGetConfigFileName = "NuGet.Config";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, NuGetFeeds> feedsByDirectory;

    private ReleaseBaseline(Dictionary<string, NuGetFeeds> feedsByDirectory)
    {
        this.feedsByDirectory = feedsByDirectory;
    }

    /// <summary>
    /// Gets the NuGet sources of all the directories.
    /// </summary>
    public IReadOnlyList<NuGetFeeds> Feeds => this.feedsByDirectory.Values.ToList();

    /// <summary>
    /// Reads the NuGet sources of the directories of the NuGet.Config files.
    /// </summary>
    /// <param name="settingsDirectories">The directories, see <see cref="GetSettingsDirectory"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The baseline, or why a NuGet.Config file could not be read.</returns>
    public static R<ReleaseBaseline, string> Create(IEnumerable<string> settingsDirectories, CancellationToken cancellationToken)
    {
        var feedsByDirectory = new Dictionary<string, NuGetFeeds>(PathComparer);
        foreach (var directory in settingsDirectories.Distinct(PathComparer))
        {
            if (!NuGetFeeds.Create(directory, Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N")), cancellationToken).TryGet(out var directoryFeeds, out var feedsError))
            {
                foreach (var feeds in feedsByDirectory.Values)
                {
                    feeds.Dispose();
                }

                return R.Error(feedsError);
            }

            feedsByDirectory.Add(directory, directoryFeeds);
        }

        return R.Success(new ReleaseBaseline(feedsByDirectory));
    }

    /// <summary>
    /// Gets the directory whose NuGet.Config files a restore of a project reads: the nearest one with such a file, from the directory of the project up.
    /// </summary>
    /// <param name="projectFilePath">The path of the project file.</param>
    /// <returns>The directory, or the directory of the project when there is none.</returns>
    public static string GetSettingsDirectory(string projectFilePath)
    {
        // A restore of a project reads the NuGet.Config files of its directory and of those above it, so projects whose nearest one is the same use the same sources.
        var projectDirectory = Path.GetDirectoryName(projectFilePath)!;
        for (var directory = projectDirectory; directory != null; directory = Path.GetDirectoryName(directory))
        {
            try
            {
                if (Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any(x => string.Equals(Path.GetFileName(x), NuGetConfigFileName, StringComparison.OrdinalIgnoreCase)))
                {
                    return directory;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A directory that cannot be read is passed over, as a restore would.
            }
        }

        return projectDirectory;
    }

    /// <summary>
    /// Describes the NuGet sources.
    /// </summary>
    /// <param name="feeds">The sources.</param>
    /// <returns>Their names, or that there are none.</returns>
    public static string DescribeSources(IEnumerable<NuGetFeeds> feeds)
    {
        var sources = feeds.SelectMany(x => x.SourceNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return sources.Count == 0 ? "it has none" : string.Join(", ", sources);
    }

    /// <summary>
    /// Finds the packages of a release. A package that is new since, and one that no source knows and whose project was not there at the base, are taken to be new and have none.
    /// </summary>
    /// <param name="packages">The packages whose versions of the release are looked for.</param>
    /// <param name="baseVersion">The version of the release.</param>
    /// <param name="getSettingsDirectories">Gets the directories of the NuGet.Config files of the projects of a package, the one that packs it first.</param>
    /// <param name="isAddedSinceBase">Gets whether all projects of a package were added since the base.</param>
    /// <param name="hasProjectFromBase">Gets whether a project of a package was there at the base.</param>
    /// <param name="globalPackages">The global packages folder.</param>
    /// <param name="baseDescription">The base of the changes, as messages name it.</param>
    /// <param name="writeWarning">Writes a warning.</param>
    /// <returns>The packages that were found, or the ids and versions of those that are missing.</returns>
    public R<List<Package>, List<string>> Find(
        IReadOnlyList<Package> packages,
        NuGetVersion baseVersion,
        Func<Package, IReadOnlyList<string>> getSettingsDirectories,
        Func<Package, bool> isAddedSinceBase,
        Func<Package, bool> hasProjectFromBase,
        GlobalPackagesFolder globalPackages,
        string baseDescription,
        Action<string> writeWarning)
    {
        var found = new List<Package>();
        var missing = new List<string>();
        var versionRange = new VersionRange(baseVersion, true, baseVersion, true);
        foreach (var package in packages)
        {
            var packageFeeds = getSettingsDirectories(package).Select(x => this.feedsByDirectory[x]).ToList();
            if ((globalPackages.Find(package.Id, versionRange) ?? packageFeeds.Select(x => x.Find(package.Id, versionRange)).FirstOrDefault(x => x != null)) is { } basePackage)
            {
                found.Add(basePackage);
            }
            else if (isAddedSinceBase(package))
            {
                continue;
            }
            else if (!hasProjectFromBase(package) && !globalPackages.Contains(package.Id) && packageFeeds.All(x => x.IsUnknown(package.Id)))
            {
                writeWarning($"{package.Id} is in neither the global packages folder nor the NuGet sources of the repository ({DescribeSources(packageFeeds)}), and no project of it is known to have been there at {baseDescription}, so it is taken to be new since then.");
            }
            else
            {
                missing.Add($"{package.Id} {baseVersion.ToNormalizedString()}");
            }
        }

        return missing.Count > 0 ? R.Error(missing) : R.Success(found);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var feeds in this.feedsByDirectory.Values)
        {
            feeds.Dispose();
        }
    }
}
