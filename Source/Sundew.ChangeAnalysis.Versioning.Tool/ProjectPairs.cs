// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectPairs.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NuGet.Versioning;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Pairs the projects that are packed with those that packed the same package at the base.
/// Several projects can pack one package id, such as a .NET tool with a project for each version of .NET, whose versions start with that of .NET: each of them is another line of versions,
/// so a project is only compared with the one of its own line, which is the one with the same target frameworks, wherever it is now.
/// When none of them has a project of its own line, the lines were joined or split, and the ones with the highest versions are compared, as the only projects of an id are.
/// </summary>
internal sealed class ProjectPairs
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Dictionary<EvaluatedProject, EvaluatedProject> baseProjects;
    private readonly Dictionary<EvaluatedProject, EvaluatedProject> headProjects;
    private readonly HashSet<string> sharedIds;
    private readonly HashSet<EvaluatedProject> comparedProjects;
    private readonly HashSet<string> idsOfUnknownProjects;

    private ProjectPairs(Dictionary<EvaluatedProject, EvaluatedProject> baseProjects, HashSet<string> sharedIds, HashSet<EvaluatedProject> comparedProjects, HashSet<string> idsOfUnknownProjects)
    {
        this.baseProjects = baseProjects;
        this.headProjects = baseProjects.ToDictionary(x => x.Value, x => x.Key, (IEqualityComparer<EvaluatedProject>)ReferenceEqualityComparer.Instance);
        this.sharedIds = sharedIds;
        this.comparedProjects = comparedProjects;
        this.idsOfUnknownProjects = idsOfUnknownProjects;
    }

    /// <summary>
    /// Pairs the projects of the two sides.
    /// </summary>
    /// <param name="head">The projects.</param>
    /// <param name="headDirectory">The root directory of the projects.</param>
    /// <param name="baseSide">The projects at the base.</param>
    /// <param name="baseDirectory">The root directory of the projects at the base.</param>
    /// <param name="baseVersion">The version of the release at the base, which tells the project that packed the package of the release, or <c>null</c>.</param>
    /// <returns>The pairs.</returns>
    public static ProjectPairs Create(IEnumerable<EvaluatedProject> head, string headDirectory, IEnumerable<EvaluatedProject> baseSide, string baseDirectory, NuGetVersion? baseVersion)
    {
        var pairs = new Dictionary<EvaluatedProject, EvaluatedProject>(ReferenceEqualityComparer.Instance);
        var sharedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var comparedProjects = new HashSet<EvaluatedProject>(ReferenceEqualityComparer.Instance);
        var idsOfUnknownProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var baseById = baseSide.Where(IsPacked).ToLookup(x => x.PackageId, StringComparer.OrdinalIgnoreCase);
        foreach (var headProjects in head.Where(IsPacked).GroupBy(x => x.PackageId, StringComparer.OrdinalIgnoreCase))
        {
            var unpairedHead = headProjects.ToList();
            var baseProjects = baseById[headProjects.Key].ToList();
            var unpairedBase = baseProjects.ToList();

            // Projects that declare the same version at the base, such as none, have no versions of their own, and neither has the only one.
            if (baseProjects.Select(x => x.Version!).Distinct(VersionComparer.VersionRelease).Skip(1).Any())
            {
                sharedIds.Add(headProjects.Key);
            }

            if (unpairedHead.Count == 1 && unpairedBase.Count == 1)
            {
                Pair((_, _) => true);
                continue;
            }

            // The same frameworks tell the line, and the path tells it when several projects have them, or when a project got other frameworks.
            bool HasSamePath(EvaluatedProject project, EvaluatedProject baseProject) => PathComparer.Equals(Path.GetRelativePath(headDirectory, project.ProjectFilePath), Path.GetRelativePath(baseDirectory, baseProject.ProjectFilePath));
            Pair((project, baseProject) => HasSameFrameworks(project, baseProject) && HasSamePath(project, baseProject));
            Pair(HasSameFrameworks);
            Pair(HasSamePath);
            if (!headProjects.Any(pairs.ContainsKey) && unpairedBase.Count > 0)
            {
                sharedIds.Remove(headProjects.Key);
                pairs.Add(unpairedHead.OrderByDescending(x => x.Version!, VersionComparer.VersionRelease).First(), unpairedBase.OrderByDescending(x => x.Version!, VersionComparer.VersionRelease).First());
            }

            // The package of the release is that of the project with its version.
            var pairedProjects = headProjects.Where(pairs.ContainsKey).ToList();
            if ((pairedProjects.FirstOrDefault(x => baseVersion != null && VersionComparer.VersionRelease.Equals(pairs[x].Version, baseVersion)) ?? pairedProjects.FirstOrDefault()) is { } comparedProject)
            {
                comparedProjects.Add(comparedProject);
                comparedProjects.Add(pairs[comparedProject]);
                if (baseProjects.Count > 1 && !(baseVersion != null && VersionComparer.VersionRelease.Equals(pairs[comparedProject].Version, baseVersion)))
                {
                    idsOfUnknownProjects.Add(headProjects.Key);
                }
            }

            void Pair(Func<EvaluatedProject, EvaluatedProject, bool> isPair)
            {
                foreach (var project in unpairedHead.ToList())
                {
                    if (unpairedBase.FirstOrDefault(x => isPair(project, x)) is { } baseProject)
                    {
                        pairs.Add(project, baseProject);
                        unpairedHead.Remove(project);
                        unpairedBase.Remove(baseProject);
                    }
                }
            }
        }

        return new ProjectPairs(pairs, sharedIds, comparedProjects, idsOfUnknownProjects);
    }

    /// <summary>
    /// Gets the project at the base that a project is compared with.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <returns>The project at the base, or <c>null</c> when the base had none.</returns>
    public EvaluatedProject? GetBase(EvaluatedProject project)
    {
        return this.baseProjects.GetValueOrDefault(project);
    }

    /// <summary>
    /// Gets the project that a project at the base is compared with.
    /// </summary>
    /// <param name="baseProject">The project at the base.</param>
    /// <returns>The project, or <c>null</c> when there is none anymore.</returns>
    public EvaluatedProject? GetHead(EvaluatedProject baseProject)
    {
        return this.headProjects.GetValueOrDefault(baseProject);
    }

    /// <summary>
    /// Gets a value indicating whether several projects packed a package at the base, with versions of their own, so that the version of the release is only that of one of them.
    /// </summary>
    /// <param name="packageId">The id of the package.</param>
    /// <returns><c>true</c> when they do.</returns>
    public bool IsShared(string packageId)
    {
        return this.sharedIds.Contains(packageId);
    }

    /// <summary>
    /// Gets a value indicating whether a project of either side is the one whose package is compared for all projects that pack its id,
    /// which is the one that packed the release, or else the first one that the other side has as well.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <returns><c>true</c> when it is.</returns>
    public bool IsCompared(EvaluatedProject project)
    {
        return this.comparedProjects.Contains(project);
    }

    /// <summary>
    /// Gets a value indicating whether the project that packed the release of a package is known, which it is not when several projects packed it at the base and none that is still there declared the version of the release.
    /// </summary>
    /// <param name="packageId">The id of the package.</param>
    /// <returns><c>true</c> when it is known.</returns>
    public bool IsReleaseProjectKnown(string packageId)
    {
        return !this.idsOfUnknownProjects.Contains(packageId);
    }

    private static bool IsPacked(EvaluatedProject project)
    {
        return project.IsGiven && project.IsPackable;
    }

    private static bool HasSameFrameworks(EvaluatedProject project, EvaluatedProject other)
    {
        return project.Frameworks.Select(x => x.Framework).ToHashSet().SetEquals(other.Frameworks.Select(x => x.Framework));
    }
}
