// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GlobalPackagesFolder.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NuGet.Versioning;

/// <summary>
/// The folder that a restore extracts packages into, with a folder for each id and one for each version below it, as a source of dependencies.
/// Nothing is downloaded: a package that no restore on the machine needed is not there.
/// </summary>
public sealed class GlobalPackagesFolder : IPackageSource
{
    private const string GlobalPackagesVariable = "NUGET_PACKAGES";
    private readonly ConcurrentDictionary<string, Package?> packages = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="GlobalPackagesFolder"/> class.
    /// </summary>
    /// <param name="path">The path of the folder.</param>
    public GlobalPackagesFolder(string path)
    {
        this.Path = path;
    }

    /// <summary>
    /// Gets the path of the folder.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets the path of the global packages folder of the user: the value of <c>NUGET_PACKAGES</c> when it is set, and <c>.nuget/packages</c> in the home folder otherwise.
    /// A setting in a NuGet.Config file that moves the folder is not read.
    /// </summary>
    /// <returns>The path.</returns>
    public static string GetDefaultPath()
    {
        var path = Environment.GetEnvironmentVariable(GlobalPackagesVariable);
        return string.IsNullOrWhiteSpace(path) ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages") : path;
    }

    /// <inheritdoc/>
    public Package? Find(string id, VersionRange versionRange)
    {
        var bestVersion = versionRange.FindBestMatch(this.GetVersions(id));
        if (bestVersion == null)
        {
            return null;
        }

        var versionPath = System.IO.Path.Combine(this.Path, id.ToLowerInvariant(), bestVersion.ToNormalizedString().ToLowerInvariant());
        return this.packages.GetOrAdd(versionPath, static x => PackageReader.ReadPackage(x).TryGet(out var package, out _) ? package : null);
    }

    /// <summary>
    /// Gets a value indicating whether the folder has a version of the specified package.
    /// </summary>
    /// <param name="id">The id of the package.</param>
    /// <returns><c>true</c> when the folder has a version of the package.</returns>
    public bool Contains(string id)
    {
        return this.GetVersions(id).Any();
    }

    private IEnumerable<NuGetVersion> GetVersions(string id)
    {
        var idPath = System.IO.Path.Combine(this.Path, id.ToLowerInvariant());
        return Directory.Exists(idPath)
            ? Directory.GetDirectories(idPath).Select(x => NuGetVersion.TryParse(System.IO.Path.GetFileName(x), out var version) ? version : null).OfType<NuGetVersion>().ToList()
            : [];
    }
}
