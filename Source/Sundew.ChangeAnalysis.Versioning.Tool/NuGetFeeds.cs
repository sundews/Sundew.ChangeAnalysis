// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NuGetFeeds.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NuGet.Common;
using NuGet.Configuration;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The NuGet sources that the NuGet.Config files of a directory of a repository configure, as a source of the packages of a release and of their dependencies.
/// A package is downloaded into a directory of its own the first time it is asked for. The sources that the mapping of package sources allows for an id are the only ones it is looked for in.
/// </summary>
internal sealed class NuGetFeeds : IPackageSource, IDisposable
{
    private readonly List<PackageSource> sources;
    private readonly PackageSourceMapping sourceMapping;
    private readonly string downloadDirectory;
    private readonly SourceCacheContext cacheContext = new();
    private readonly ConcurrentDictionary<string, Package?> packages = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, VersionLookup> versions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentBag<string> problems = [];
    private readonly CancellationToken cancellationToken;

    private NuGetFeeds(List<PackageSource> sources, PackageSourceMapping sourceMapping, string downloadDirectory, CancellationToken cancellationToken)
    {
        this.sources = sources;
        this.sourceMapping = sourceMapping;
        this.downloadDirectory = downloadDirectory;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>
    /// Gets the names of the sources.
    /// </summary>
    public IEnumerable<string> SourceNames => this.sources.Select(x => x.Name);

    /// <summary>
    /// Gets what went wrong when a source was asked, such as a source that could not be reached.
    /// </summary>
    public IEnumerable<string> Problems => this.problems.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    /// <summary>
    /// Creates the NuGet sources that a restore in the specified directory uses: those of the NuGet.Config files in it and in the directories above it, and those of the user and the machine.
    /// </summary>
    /// <param name="directory">The directory, such as that of a project.</param>
    /// <param name="downloadDirectory">The directory that packages are downloaded into.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sources, or why the settings could not be read, such as a NuGet.Config file that is not valid.</returns>
    public static R<NuGetFeeds, string> Create(string directory, string downloadDirectory, CancellationToken cancellationToken)
    {
        try
        {
            var settings = Settings.LoadDefaultSettings(directory);
            var sources = new PackageSourceProvider(settings).LoadPackageSources().Where(x => x.IsEnabled).ToList();
            return R.Success(new NuGetFeeds(sources, PackageSourceMapping.GetPackageSourceMapping(settings), downloadDirectory, cancellationToken));
        }
        catch (Exception exception) when (exception is NuGetConfigurationException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return R.Error($"The NuGet settings for '{directory}' could not be read: {exception.Message}");
        }
    }

    /// <inheritdoc/>
    public Package? Find(string id, VersionRange versionRange)
    {
        // A source is asked from the thread that compares, which waits for it anyway.
        var available = this.versions.GetOrAdd(id, this.GetVersions).Versions;
        var bestVersion = versionRange.FindBestMatch(available.Select(x => x.Version).Distinct());
        if (bestVersion == null)
        {
            return null;
        }

        var source = available.First(x => x.Version == bestVersion).Source;
        return this.packages.GetOrAdd($"{id}/{bestVersion.ToNormalizedString()}", _ => this.Download(source, id, bestVersion));
    }

    /// <summary>
    /// Gets a value indicating whether no source has any version of the specified package: at least one source was asked for it, and every source that was asked answered without one.
    /// A source that could not be asked, or a mapping of package sources that allows none for the id, leaves it unknown whether a source has it.
    /// </summary>
    /// <param name="id">The id of the package.</param>
    /// <returns><c>true</c> when the sources are known not to have the package.</returns>
    public bool IsUnknown(string id)
    {
        var lookup = this.versions.GetOrAdd(id, this.GetVersions);
        return lookup.IsComplete && lookup.Versions.Count == 0;
    }

    /// <summary>
    /// Deletes the packages that were downloaded.
    /// </summary>
    public void Dispose()
    {
        this.cacheContext.Dispose();
        try
        {
            if (Directory.Exists(this.downloadDirectory))
            {
                Directory.Delete(this.downloadDirectory, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is left behind is in the directory for temporary files.
        }
    }

    private FindPackageByIdResource? GetResource(PackageSource source)
    {
        return Repository.Factory.GetCoreV3(source).GetResourceAsync<FindPackageByIdResource>(this.cancellationToken).GetAwaiter().GetResult();
    }

    private VersionLookup GetVersions(string id)
    {
        var configuredSources = this.sourceMapping.IsEnabled ? this.sourceMapping.GetConfiguredPackageSources(id) : null;
        var result = new List<(PackageSource Source, NuGetVersion Version)>();
        var askedSources = 0;
        var isComplete = true;
        foreach (var source in this.sources.Where(x => configuredSources == null || configuredSources.Contains(x.Name, StringComparer.OrdinalIgnoreCase)))
        {
            askedSources++;
            try
            {
                var resource = this.GetResource(source);
                if (resource == null)
                {
                    isComplete = false;
                    continue;
                }

                var sourceVersions = resource.GetAllVersionsAsync(id, this.cacheContext, NullLogger.Instance, this.cancellationToken).GetAwaiter().GetResult();
                result.AddRange(sourceVersions.Select(x => (source, x)));
            }
            catch (Exception exception) when (exception is FatalProtocolException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
            {
                isComplete = false;
                this.problems.Add($"The NuGet source {source.Name} could not be asked for {id}: {exception.Message}");
            }
        }

        return new VersionLookup(result, askedSources > 0 && isComplete);
    }

    private Package? Download(PackageSource source, string id, NuGetVersion version)
    {
        try
        {
            var resource = this.GetResource(source);
            if (resource == null)
            {
                return null;
            }

            Directory.CreateDirectory(this.downloadDirectory);
            var path = Path.Combine(this.downloadDirectory, $"{id.ToLowerInvariant()}.{version.ToNormalizedString().ToLowerInvariant()}.nupkg");
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                if (!resource.CopyNupkgToStreamAsync(id, version, stream, this.cacheContext, NullLogger.Instance, this.cancellationToken).GetAwaiter().GetResult())
                {
                    return null;
                }
            }

            if (PackageReader.ReadPackage(path).TryGet(out var package, out var error))
            {
                return package;
            }

            this.problems.Add($"The package {id} {version.ToNormalizedString()} of the NuGet source {source.Name} could not be read: {error.Message}");
            return null;
        }
        catch (Exception exception) when (exception is FatalProtocolException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            this.problems.Add($"The package {id} {version.ToNormalizedString()} could not be downloaded from the NuGet source {source.Name}: {exception.Message}");
            return null;
        }
    }

    private sealed record VersionLookup(IReadOnlyList<(PackageSource Source, NuGetVersion Version)> Versions, bool IsComplete);
}
