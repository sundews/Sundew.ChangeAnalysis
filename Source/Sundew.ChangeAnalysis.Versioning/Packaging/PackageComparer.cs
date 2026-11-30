// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Compares two versions of a package as code that references it sees them.
/// For each framework of the code, the assemblies that it compiles against in the base are compared with those that it compiles against now,
/// so that a framework that was replaced by a compatible one is compared with the one that replaced it. Then the dependencies, the other files and the metadata are compared.
/// </summary>
public static class PackageComparer
{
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
        var baseLoader = new PackageAssemblyLoader(basePackage, options.BaseDependencySources, notes);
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

        CompareAssemblies(supported, baseLoader, loader, findings, options, cancellationToken);

        // A package without assemblies, such as one that only brings others, still has dependencies for frameworks.
        var dependencyFrameworks = supported.Count > 0 || baseFrameworks.Count > 0
            ? supported.Select(x => x.Consumer).ToList()
            : basePackage.DependencyGroups.Select(x => x.Framework).Union(package.DependencyGroups.Select(x => x.Framework)).OrderBy(x => x.GetShortFolderName(), StringComparer.Ordinal).ToList();
        CompareDependencies(basePackage, package, dependencyFrameworks, supported, baseLoader, loader, findings, options, notes, cancellationToken);
        CompareFiles(basePackage, package, findings);
        return new PackageComparison(basePackage, package, findings.ToValueArray(), notes.Distinct(StringComparer.Ordinal).ToValueArray());
    }

    private static void CompareAssemblies(
        List<(NuGetFramework Consumer, NuGetFramework Base, NuGetFramework Current)> supported,
        PackageAssemblyLoader baseLoader,
        PackageAssemblyLoader loader,
        FindingList findings,
        PackageComparisonOptions options,
        CancellationToken cancellationToken)
    {
        var comparisons = new Dictionary<(NuGetFramework Base, NuGetFramework Current, string FileName), ApiComparison>();
        foreach (var (consumer, baseFramework, framework) in supported)
        {
            var baseAssemblies = baseLoader.Load(baseFramework).Assemblies;
            var assemblies = loader.Load(framework).Assemblies;
            foreach (var fileName in baseAssemblies.Keys.Where(x => !assemblies.ContainsKey(x)).Order(StringComparer.OrdinalIgnoreCase))
            {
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
                    var isInPublicApi = change == DependencyChange.RaisedToNewMajor && IsInPublicApi(dependency.Id, consumer, supported, baseLoader, loader, apiAssemblyNames);
                    var apiLevel = isInPublicApi && options.ComparesDependencyApis ? GetDependencyApiLevel(baseDependency, dependency, options, apiLevels, notes, cancellationToken) : null;
                    var difference = new PackageDifference.DependencyChanged(baseDependency, dependency, change, isInPublicApi, apiLevel);
                    findings.Add(difference, null, consumer);
                    if (change == DependencyChange.RaisedToNewMajor && VersioningRules.GetRule(difference) != VersioningRules.ApiDependencyRaisedToNewMajor)
                    {
                        // A consumer that uses the dependency as well gets the new major version with this one, and what it was written for may not work with it.
                        notes.Add($"The dependency on {dependency.Id} was raised to a new major version, {dependency.Versions}, which is a minor change of this package: a consumer that also uses {dependency.Id} gets that version, and code of it that was written for {baseDependency.Versions} may break.");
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
            var comparison = Compare(basePackage, package, options with { ComparesDependencyApis = false }, cancellationToken);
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

    private static void CompareFiles(Package basePackage, Package package, FindingList findings)
    {
        var baseFiles = basePackage.Files.ToDictionary(x => x.Path, x => x.Hash, StringComparer.OrdinalIgnoreCase);
        var files = package.Files.ToDictionary(x => x.Path, x => x.Hash, StringComparer.OrdinalIgnoreCase);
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
