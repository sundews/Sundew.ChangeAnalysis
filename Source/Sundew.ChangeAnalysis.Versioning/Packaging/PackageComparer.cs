// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Compares two versions of a package as code that references it sees them.
/// For each framework of the code, the assemblies that it compiles against in the base are compared with those that it compiles against now,
/// so that a framework that was replaced by a compatible one is compared with the one that replaced it. Then the dependencies, the other files and the metadata are compared.
/// </summary>
public static class PackageComparer
{
    private static readonly string[] BuiltToolExtensions = [".dll", ".exe", ".pdb"];

    /// <summary>
    /// Compares two versions of a package.
    /// </summary>
    /// <param name="basePackage">The version that consumers have, which is the base.</param>
    /// <param name="package">The version that is compared to it.</param>
    /// <param name="options">The options, or <c>null</c> for the default options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The findings.</returns>
    public static PackageComparison Compare(Package basePackage, Package package, PackageComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= PackageComparisonOptions.Default;
        var notes = new List<string>();
        var findings = new FindingList();

        // The public API is compared with the package that options give, such as the package of a release for a package that was compiled from its projects, and the rest with the base package.
        var apiBase = options.ApiBase ?? basePackage;
        var baseLoader = new PackageAssemblyLoader(apiBase, options.BaseDependencySources, notes);
        var loader = new PackageAssemblyLoader(package, options.DependencySources, notes);
        var baseFrameworks = basePackage.Frameworks.Select(x => x.Framework).ToList();
        var frameworks = package.Frameworks.Select(x => x.Framework).ToList();

        // The frameworks of the code that uses the package are those that either version targets.
        var supported = new List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)>();
        foreach (var consumer in baseFrameworks.Union(frameworks).OrderBy(x => x.GetShortFolderName(), StringComparer.Ordinal))
        {
            var baseFramework = PackageAssemblyLoader.GetNearest(basePackage, consumer)?.Framework;
            var framework = PackageAssemblyLoader.GetNearest(package, consumer)?.Framework;
            if (baseFramework == null)
            {
                continue;
            }

            if (framework == null)
            {
                findings.Add(new PackageDifference.FrameworkDropped(consumer));
                continue;
            }

            supported.Add((consumer, baseFramework, framework));
        }

        foreach (var framework in frameworks.Where(x => !baseFrameworks.Contains(x)))
        {
            findings.Add(new PackageDifference.FrameworkAdded(framework));
        }

        // A package without assemblies, such as one that was made from its project without compiling it, has no API to compare.
        var comparesApi = options.ComparesApi && HasAssemblies(apiBase) && HasAssemblies(package);
        var apiSupported = ReferenceEquals(apiBase, basePackage) ? supported : GetSupported(apiBase, package);
        if (comparesApi)
        {
            CompareAssemblies(apiSupported, baseLoader, loader, findings, options, package.Api is PackageApi.Predicted ? basePackage : null, notes, cancellationToken);
        }

        // A package without assemblies, such as one that only brings others, still has dependencies for frameworks.
        var dependencyFrameworks = supported.Count > 0 || baseFrameworks.Count > 0
            ? supported.Select(x => x.Consumer).ToList()
            : basePackage.DependencyGroups.Select(x => x.Framework).Union(package.DependencyGroups.Select(x => x.Framework)).OrderBy(x => x.GetShortFolderName(), StringComparer.Ordinal).ToList();
        CompareDependencies(basePackage, package, dependencyFrameworks, apiSupported, baseLoader, loader, findings, options with { ComparesApi = comparesApi }, notes, cancellationToken);
        CompareFiles(basePackage, package, findings, options);
        return new PackageComparison(basePackage, package, findings.ToValueArray(), notes.Distinct(StringComparer.Ordinal).ToValueArray())
        {
            IsApiCompared = comparesApi,
            ApiNote = package.Api is PackageApi.NotPredicted notPredicted ? notPredicted.Reason : apiBase.Api is PackageApi.NotPredicted baseNotPredicted ? baseNotPredicted.Reason : null,
            ApiBasePackage = comparesApi && !ReferenceEquals(apiBase, basePackage) ? apiBase : null,
        };
    }

    private static bool HasAssemblies(Package package)
    {
        return package.Api is PackageApi.Assemblies or PackageApi.Predicted;
    }

    private static List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)> GetSupported(Package basePackage, Package package)
    {
        // The frameworks whose assemblies both versions have, for code that targets either.
        var supported = new List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)>();
        foreach (var consumer in basePackage.Frameworks.Select(x => x.Framework).Union(package.Frameworks.Select(x => x.Framework)).OrderBy(x => x.GetShortFolderName(), StringComparer.Ordinal))
        {
            if (PackageAssemblyLoader.GetNearest(basePackage, consumer)?.Framework is { } baseFramework && PackageAssemblyLoader.GetNearest(package, consumer)?.Framework is { } framework)
            {
                supported.Add((consumer, baseFramework, framework));
            }
        }

        return supported;
    }

    private static void CompareAssemblies(
        List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)> supported,
        PackageAssemblyLoader baseLoader,
        PackageAssemblyLoader loader,
        FindingList findings,
        PackageComparisonOptions options,
        Package? projectBase,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var comparisons = new Dictionary<(NuGetFramework Base, NuGetFramework Current, string FileName), ApiComparison>();
        foreach (var (consumer, baseFramework, framework) in supported)
        {
            var baseAssemblies = baseLoader.Load(baseFramework).Assemblies;
            var assemblies = loader.Load(framework).Assemblies;
            foreach (var fileName in baseAssemblies.Keys.Where(x => !assemblies.ContainsKey(x)).Order(StringComparer.OrdinalIgnoreCase))
            {
                // The assemblies that are compiled from projects are those that the projects build. One of the release that the project did not build at the base either was packed by other means,
                // such as items or targets of the project, so whether it is still packed is not known.
                if (projectBase != null && !projectBase.DebugInformation.Any(x => !x.IsTool && string.Equals(x.FileName, fileName, StringComparison.OrdinalIgnoreCase)))
                {
                    notes.Add($"lib/{baseFramework.GetShortFolderName()}/{fileName} of the release is not built by the project, so its API is not compared.");
                    continue;
                }

                findings.Add(new PackageDifference.AssemblyRemoved(fileName), fileName, consumer);
            }

            foreach (var fileName in assemblies.Keys.Where(x => !baseAssemblies.ContainsKey(x)).Order(StringComparer.OrdinalIgnoreCase))
            {
                findings.Add(new PackageDifference.AssemblyAdded(fileName), fileName, consumer);
            }

            foreach (var fileName in baseAssemblies.Keys.Where(assemblies.ContainsKey).Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = (baseFramework, framework, fileName);
                if (!comparisons.TryGetValue(key, out var comparison))
                {
                    comparison = ApiComparer.Compare(baseAssemblies[fileName], assemblies[fileName], options.Api, cancellationToken);
                    comparisons.Add(key, comparison);
                }

                foreach (var finding in comparison.Findings)
                {
                    findings.Add(finding.Rule, finding.SymbolId, finding.Message, fileName, consumer);
                }
            }
        }
    }

    private static void CompareDependencies(
        Package basePackage,
        Package package,
        List<NuGetFramework> frameworks,
        List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)> supported,
        PackageAssemblyLoader baseLoader,
        PackageAssemblyLoader loader,
        FindingList findings,
        PackageComparisonOptions options,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var apiAssemblyNames = new Dictionary<IAssemblySymbol, ISet<string>>(SymbolEqualityComparer.Default);
        var apiLevels = new Dictionary<(string Id, string? BaseVersions, string? Versions), ChangeLevel?>();
        foreach (var consumer in frameworks)
        {
            var baseDependencies = PackageAssemblyLoader.GetDependencies(basePackage, consumer).ToDictionary(GetKey, StringComparer.OrdinalIgnoreCase);
            var dependencies = PackageAssemblyLoader.GetDependencies(package, consumer).ToDictionary(GetKey, StringComparer.OrdinalIgnoreCase);
            foreach (var dependency in baseDependencies.Where(x => !dependencies.ContainsKey(x.Key)).Select(x => x.Value))
            {
                findings.Add(new PackageDifference.DependencyRemoved(dependency), null, consumer);
            }

            foreach (var dependency in dependencies.Where(x => !baseDependencies.ContainsKey(x.Key)).Select(x => x.Value))
            {
                findings.Add(new PackageDifference.DependencyAdded(dependency), null, consumer);
            }

            foreach (var (key, dependency) in dependencies.Where(x => baseDependencies.ContainsKey(x.Key)))
            {
                var baseDependency = baseDependencies[key];
                if (GetChange(baseDependency, dependency) is { } change)
                {
                    if (IsRaisedWithPackage(basePackage, package, baseDependency, dependency, change, options))
                    {
                        change = DependencyChange.RaisedWithPackage;
                    }

                    // Without the API, whether the types of the dependency are in it is not known, and the dependency is taken to be one whose types are not.
                    var isInPublicApi = change == DependencyChange.RaisedToNewMajor && options.ComparesApi && IsInPublicApi(dependency.Id, consumer, supported, baseLoader, loader, apiAssemblyNames);
                    var apiLevel = isInPublicApi && options.ComparesDependencyApis ? GetDependencyApiLevel(baseDependency, dependency, options, apiLevels, notes, cancellationToken) : null;
                    var difference = new PackageDifference.DependencyChanged(baseDependency, dependency, change, isInPublicApi, apiLevel, options.ComparesApi);
                    findings.Add(difference, null, consumer);
                    if (change == DependencyChange.RaisedToNewMajor && VersioningRules.GetRule(difference) != VersioningRules.ApiDependencyRaisedToNewMajor)
                    {
                        // A consumer that uses the dependency as well gets the new major version with this one, and what it was written for may not work with it.
                        notes.Add($"The dependency on {dependency.Id} was raised to a new major version, {dependency.Versions}, which is {(options.ComparesApi ? "a minor change of this package" : "taken for a minor change of this package until the build tells whether its types are in the public API")}: a consumer that also uses {dependency.Id} gets that version, and code of it that was written for {baseDependency.Versions} may break.");
                    }
                }
            }
        }
    }

    private static ChangeLevel? GetDependencyApiLevel(
        PackageDependency baseDependency,
        PackageDependency dependency,
        PackageComparisonOptions options,
        Dictionary<(string Id, string? BaseVersions, string? Versions), ChangeLevel?> apiLevels,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        // The versions of the dependency that a restore picks, the lowest that the ranges allow, are compared by their API alone: assemblies, frameworks and the API of the assemblies.
        var key = (dependency.Id.ToLowerInvariant(), baseDependency.VersionRange?.ToNormalizedString(), dependency.VersionRange?.ToNormalizedString());
        if (apiLevels.TryGetValue(key, out var known))
        {
            return known;
        }

        ChangeLevel? level = null;
        var basePackage = baseDependency.VersionRange == null ? null : options.BaseDependencySources.Select(x => x.Find(baseDependency.Id, baseDependency.VersionRange)).FirstOrDefault(x => x != null);
        var package = dependency.VersionRange == null ? null : options.DependencySources.Select(x => x.Find(dependency.Id, dependency.VersionRange)).FirstOrDefault(x => x != null);
        if (basePackage == null || package == null)
        {
            notes.Add($"The versions {baseDependency.Versions} and {dependency.Versions} of the dependency on {dependency.Id} are not both found, so whether its public API has major changes is not known, and raising it is taken to be a major change.");
        }
        else
        {
            var comparison = Compare(basePackage, package, options with { ComparesDependencyApis = false, ApiBase = null }, cancellationToken);
            level = comparison.Findings
                .Where(x => x.Assembly != null || x.Rule == VersioningRules.TargetFrameworkDropped)
                .Select(x => x.Level)
                .DefaultIfEmpty(ChangeLevel.None)
                .Max();
        }

        apiLevels.Add(key, level);
        return level;
    }

    private static string GetKey(PackageDependency dependency)
    {
        // A package and a shared framework of the same name are not the same dependency.
        return dependency.Kind == PackageDependencyKind.FrameworkReference ? "framework:" + dependency.Id : dependency.Id;
    }

    private static HashSet<(string Folder, string Name)> GetBuiltToolFiles(Package package, IReadOnlySet<string> assemblyNames)
    {
        // The debug information of the package tells where the assemblies of a tool whose sources are compared are, which the base of the package, read without its symbols, may not tell.
        return package.DebugInformation
            .Where(x => x.IsTool && assemblyNames.Contains(x.Name))
            .Select(x => (x.AssemblyPath[..(x.AssemblyPath.LastIndexOf('/') + 1)], x.Name))
            .ToHashSet();
    }

    private static bool IsBuiltToolFile(string path, HashSet<(string Folder, string Name)> builtToolFiles)
    {
        // An assembly, its debug information and its satellite assemblies, in a folder of a culture below that of the assembly.
        if (builtToolFiles.Count == 0)
        {
            return false;
        }

        var separator = path.LastIndexOf('/');
        var folder = path[..(separator + 1)];
        var fileName = path[(separator + 1)..];
        var extension = Path.GetExtension(fileName);
        if (!BuiltToolExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = Path.GetFileNameWithoutExtension(fileName);
        if (builtToolFiles.Any(x => string.Equals(x.Folder, folder, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        const string satelliteSuffix = ".resources";
        var parentSeparator = separator > 0 ? path.LastIndexOf('/', separator - 1) : -1;
        return name.EndsWith(satelliteSuffix, StringComparison.OrdinalIgnoreCase) && parentSeparator >= 0
            && builtToolFiles.Any(x => string.Equals(x.Folder, path[..(parentSeparator + 1)], StringComparison.OrdinalIgnoreCase) && string.Equals(x.Name, name[..^satelliteSuffix.Length], StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsRaisedWithPackage(Package basePackage, Package package, PackageDependency baseDependency, PackageDependency dependency, DependencyChange change, PackageComparisonOptions options)
    {
        // A package of the same repository is released with the same version, so a dependency on it follows the version of the package and tells nothing of its own.
        // One that is raised to a new major version is compared as any other, as what its API changed tells consumers of the API of this package,
        // and so is one whose range changed besides its lowest version, such as one that was pinned or given an upper bound.
        return change == DependencyChange.RaisedWithinMajor
            && options.SharedVersionPackageIds.Contains(dependency.Id)
            && baseDependency.VersionRange is { MinVersion: { } baseVersion } baseRange && baseVersion.Equals(basePackage.Version)
            && dependency.VersionRange is { MinVersion: { } version } range && version.Equals(package.Version)
            && GetFollowingKind(baseRange) is { } kind && kind == GetFollowingKind(range);
    }

    private static bool? GetFollowingKind(VersionRange range)
    {
        // A range that follows the version of the package is the version and up (false) or exactly the version (true). One with an upper bound of its own does not follow it.
        if (!range.IsMinInclusive)
        {
            return null;
        }

        return !range.HasUpperBound ? false : range.IsMaxInclusive && range.MinVersion != null && range.MinVersion.Equals(range.MaxVersion) ? true : null;
    }

    private static DependencyChange? GetChange(PackageDependency before, PackageDependency after)
    {
        if (before.Kind == PackageDependencyKind.FrameworkReference)
        {
            return null;
        }

        var isSameRange = Equals(before.VersionRange, after.VersionRange);
        switch (before.Kind, after.Kind)
        {
            case (PackageDependencyKind.BuildOnly, PackageDependencyKind.BuildOnly):
                return isSameRange ? null : DependencyChange.BuildOnlyChanged;
            case (PackageDependencyKind.BuildOnly, _):
                return DependencyChange.MadeCompiledAgainst;
            case (_, PackageDependencyKind.BuildOnly):
                return DependencyChange.MadeBuildOnly;
        }

        if (isSameRange)
        {
            return null;
        }

        var baseVersion = before.VersionRange?.MinVersion;
        var version = after.VersionRange?.MinVersion;
        if (baseVersion == null || version == null)
        {
            return baseVersion == null && version == null ? DependencyChange.RangeChanged : baseVersion == null ? DependencyChange.RaisedToNewMajor : DependencyChange.Lowered;
        }

        if (version > baseVersion)
        {
            return version.Major > baseVersion.Major ? DependencyChange.RaisedToNewMajor : DependencyChange.RaisedWithinMajor;
        }

        return version < baseVersion ? DependencyChange.Lowered : DependencyChange.RangeChanged;
    }

    private static bool IsInPublicApi(
        string dependencyId,
        NuGetFramework consumer,
        List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)> supported,
        PackageAssemblyLoader baseLoader,
        PackageAssemblyLoader loader,
        Dictionary<IAssemblySymbol, ISet<string>> apiAssemblyNames)
    {
        // A dependency is in the API when the API of either version uses a type of one of its assemblies.
        var match = supported.FirstOrDefault(x => x.Consumer == consumer);
        if (match.Consumer == null)
        {
            return false;
        }

        foreach (var loadedFramework in new[] { baseLoader.Load(match.Base), loader.Load(match.Current) })
        {
            var dependencyNames = loadedFramework.DependencyAssemblyNames.TryGetValue(dependencyId, out var names) ? names : new HashSet<string>([dependencyId], StringComparer.OrdinalIgnoreCase);
            foreach (var assembly in loadedFramework.Assemblies.Values)
            {
                if (!apiAssemblyNames.TryGetValue(assembly, out var usedNames))
                {
                    usedNames = ApiReferences.GetAssemblyNames(assembly);
                    apiAssemblyNames.Add(assembly, usedNames);
                }

                if (usedNames.Overlaps(dependencyNames))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void CompareFiles(Package basePackage, Package package, FindingList findings, PackageComparisonOptions options)
    {
        var builtToolFiles = GetBuiltToolFiles(package, options.ToolAssembliesWithComparedSources);
        var baseFiles = basePackage.Files.Where(x => !IsBuiltToolFile(x.Path, builtToolFiles)).ToDictionary(x => x.Path, x => x.Hash, StringComparer.OrdinalIgnoreCase);
        var files = package.Files.Where(x => !IsBuiltToolFile(x.Path, builtToolFiles)).ToDictionary(x => x.Path, x => x.Hash, StringComparer.OrdinalIgnoreCase);
        foreach (var path in baseFiles.Keys.Union(files.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            var change = !files.TryGetValue(path, out var hash) ? PackedFileChange.Removed : !baseFiles.TryGetValue(path, out var baseHash) ? PackedFileChange.Added : hash == baseHash ? (PackedFileChange?)null : PackedFileChange.Changed;
            if (change != null)
            {
                findings.Add(new PackageDifference.PackedFileChanged(path, change.Value));
            }
        }

        var baseMetadata = basePackage.Metadata.ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
        var metadata = package.Metadata.ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
        foreach (var name in baseMetadata.Keys.Union(metadata.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var before = baseMetadata.GetValueOrDefault(name);
            var after = metadata.GetValueOrDefault(name);
            if (before != after)
            {
                findings.Add(new PackageDifference.MetadataChanged(name, before, after));
            }
        }
    }

    /// <summary>
    /// The findings in the order they were found, where the same finding for another framework adds the framework to the finding.
    /// </summary>
    internal sealed class FindingList
    {
        private readonly List<(VersioningRule Rule, string Subject, string Message, string? Assembly, List<string> Frameworks)> findings = [];
        private readonly Dictionary<(string RuleId, string Subject, string Message, string? Assembly), int> indices = [];

        public void Add(PackageDifference difference, string? assembly = null, NuGetFramework? framework = null)
        {
            this.Add(VersioningRules.GetRule(difference), difference.Subject, difference.Message, assembly, framework);
        }

        public void Add(VersioningRule rule, string subject, string message, string? assembly, NuGetFramework? framework)
        {
            var key = (rule.Id, subject, message, assembly);
            if (!this.indices.TryGetValue(key, out var index))
            {
                index = this.findings.Count;
                this.indices.Add(key, index);
                this.findings.Add((rule, subject, message, assembly, []));
            }

            var frameworkName = framework?.GetShortFolderName();
            if (frameworkName != null && !this.findings[index].Frameworks.Contains(frameworkName, StringComparer.Ordinal))
            {
                this.findings[index].Frameworks.Add(frameworkName);
            }
        }

        public ValueArray<PackageFinding> ToValueArray()
        {
            return this.findings.Select(x => new PackageFinding(x.Rule, x.Subject, x.Message, x.Assembly, x.Frameworks.ToValueArray())).ToValueArray();
        }
    }
}
