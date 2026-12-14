// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageDifference.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Frameworks;

/// <summary>
/// A difference between two versions of a package that is not in the public API of an assembly: its frameworks, its assemblies, its dependencies and its other files.
/// A difference says what changed and nothing about what that means for a version: <see cref="VersioningRules.GetRule(PackageDifference)"/> gives the rule that it falls under.
/// </summary>
/// <param name="Subject">What the difference is about: a framework, an assembly, a dependency, a file or an element of the metadata.</param>
/// <param name="Message">The message that describes the difference.</param>
public closed partial record PackageDifference(string Subject, string Message)
{
    private static string Describe(PackageDependency before, PackageDependency after, DependencyChange change, bool isInPublicApi, ChangeLevel? dependencyApiLevel, bool isApiCompared)
    {
        return change switch
        {
            DependencyChange.RaisedToNewMajor when !isApiCompared => $"The dependency on {after.Id} was raised from {before.Versions} to {after.Versions}, a new major version, and whether its types are in the public API is not known before the build: compared with the packages of the build, it is a major change (MA04) when they are and its own public API has major changes.",
            DependencyChange.RaisedToNewMajor => $"The dependency on {after.Id} was raised from {before.Versions} to {after.Versions}, a new major version{DescribeApiLevel(dependencyApiLevel)}, and its types are {(isInPublicApi ? string.Empty : "not ")}in the public API.",
            DependencyChange.RaisedWithinMajor => $"The dependency on {after.Id} was raised from {before.Versions} to {after.Versions}, within the same major version.",
            DependencyChange.Lowered => $"The dependency on {after.Id} was lowered from {before.Versions} to {after.Versions}.",
            DependencyChange.BuildOnlyChanged => $"The dependency on {after.Id}, which only the build uses, changed from {before.Versions} to {after.Versions}.",
            DependencyChange.MadeBuildOnly => $"The dependency on {after.Id} is no longer compiled against: its compile assets are excluded.",
            DependencyChange.MadeCompiledAgainst => $"The dependency on {after.Id} was only used by the build and is now compiled against.",
            DependencyChange.RaisedWithPackage => $"The dependency on {after.Id} was raised from {before.Versions} to {after.Versions} with the version of the package, which it shares.",
            _ => $"The versions of the dependency on {after.Id} changed from {before.Versions} to {after.Versions}.",
        };
    }

    private static string DescribeApiLevel(ChangeLevel? dependencyApiLevel)
    {
        return dependencyApiLevel switch
        {
            null => string.Empty,
            ChangeLevel.Major => " whose public API has major changes",
            ChangeLevel.None => " whose public API has no change that the comparison sees",
            _ => $" whose public API has {dependencyApiLevel.Value.ToString().ToLowerInvariant()} changes only",
        };
    }

    private static string Capitalize(string text)
    {
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>
    /// Code that targets a framework that the base supports cannot use the package: neither the framework nor one that is compatible with it is supported.
    /// </summary>
    /// <param name="Framework">The framework of the base.</param>
    public sealed partial record FrameworkDropped(NuGetFramework Framework)
        : PackageDifference(Framework.GetShortFolderName(), $"The framework {Framework.GetShortFolderName()} is no longer supported, and no framework of the package is compatible with it.");

    /// <summary>
    /// The package targets a framework that the base did not.
    /// </summary>
    /// <param name="Framework">The framework.</param>
    public sealed partial record FrameworkAdded(NuGetFramework Framework)
        : PackageDifference(Framework.GetShortFolderName(), $"The framework {Framework.GetShortFolderName()} was added.");

    /// <summary>
    /// Code that compiled against an assembly of the base no longer gets it.
    /// </summary>
    /// <param name="FileName">The file name of the assembly.</param>
    public sealed partial record AssemblyRemoved(string FileName)
        : PackageDifference(FileName, $"The assembly '{FileName}' was removed.");

    /// <summary>
    /// Code compiles against an assembly that it did not get from the base.
    /// </summary>
    /// <param name="FileName">The file name of the assembly.</param>
    public sealed partial record AssemblyAdded(string FileName)
        : PackageDifference(FileName, $"The assembly '{FileName}' was added.");

    /// <summary>
    /// The package depends on a package or a shared framework that the base did not.
    /// </summary>
    /// <param name="Dependency">The dependency.</param>
    public sealed partial record DependencyAdded(PackageDependency Dependency)
        : PackageDifference(Dependency.Id, $"{Capitalize(Dependency.ToString())} was added.");

    /// <summary>
    /// The package no longer depends on a package or a shared framework that the base depended on.
    /// </summary>
    /// <param name="Dependency">The dependency of the base.</param>
    public sealed partial record DependencyRemoved(PackageDependency Dependency)
        : PackageDifference(Dependency.Id, $"{Capitalize(Dependency.ToString())} was removed.");

    /// <summary>
    /// A dependency accepts other versions, or is used in another way.
    /// </summary>
    /// <param name="Before">The dependency of the base.</param>
    /// <param name="After">The dependency.</param>
    /// <param name="Change">How it changed.</param>
    /// <param name="IsInPublicApi">Whether types of the dependency are in the public API of the package, before or after the change.</param>
    /// <param name="DependencyApiLevel">The level of the changes of the public API of the dependency itself, from the comparison of its two versions,
    /// or <c>null</c> when they were not compared: a dependency that is raised to a new major version and whose types are in the public API is compared, when both versions are found.</param>
    /// <param name="IsApiCompared">Whether the public API of the package was compared, which tells whether the types of the dependency are in it. It is not for a package that was made from its project.</param>
    public sealed partial record DependencyChanged(PackageDependency Before, PackageDependency After, DependencyChange Change, bool IsInPublicApi, ChangeLevel? DependencyApiLevel = null, bool IsApiCompared = true)
        : PackageDifference(After.Id, Describe(Before, After, Change, IsInPublicApi, DependencyApiLevel, IsApiCompared));

    /// <summary>
    /// A file other than an assembly that code compiles against was added, removed or changed: a README, documentation, content, a tool or an analyzer.
    /// </summary>
    /// <param name="Path">The path of the file in the package.</param>
    /// <param name="Change">How it changed.</param>
    public sealed partial record PackedFileChanged(string Path, PackedFileChange Change)
        : PackageDifference(Path, $"The file '{Path}' was {Change.ToString().ToLowerInvariant()}.");

    /// <summary>
    /// An element of the metadata of the package was added, removed or changed, such as its description.
    /// </summary>
    /// <param name="Name">The name of the element.</param>
    /// <param name="Before">The value of the base, or <c>null</c> when the element was added.</param>
    /// <param name="After">The value, or <c>null</c> when the element was removed.</param>
    public sealed partial record MetadataChanged(string Name, string? Before, string? After)
        : PackageDifference(Name, $"The metadata '{Name}' was {(Before == null ? "added" : After == null ? "removed" : "changed")}.");
}
