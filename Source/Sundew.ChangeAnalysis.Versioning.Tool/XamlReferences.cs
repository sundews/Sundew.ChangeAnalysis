// --------------------------------------------------------------------------------------------------------------------
// <copyright file="XamlReferences.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.DesignTime;
using Sundew.ChangeAnalysis.Versioning.Projects;
using Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

/// <summary>
/// Runs the design-time builds of WPF projects again whose XAML could not be compiled, with the assemblies of the projects that they reference.
/// The markup compiler reads the assemblies of the types that the XAML uses, and those of the other projects of the repository are not built.
/// They are compiled in memory instead, and written to where the design-time builds expect them, which is in the temporary folder of sva.
/// </summary>
internal static class XamlReferences
{
    private const string IntermediateRootProperty = "SvaIntermediateRoot";

    // MSBuild gives the result it already has for the same project and the same global properties, so the second build has one more.
    private const string HasReferencesProperty = "SvaHasReferences";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Builds the projects whose XAML could not be compiled again. One whose XAML still cannot be compiled keeps its errors.
    /// </summary>
    /// <param name="runner">The runner of the design-time builds.</param>
    /// <param name="globalProperties">The global properties of the first builds.</param>
    /// <param name="projects">The projects by their paths, with all projects that they reference.</param>
    /// <param name="keepsXamlTypeHelper">Whether the assembly of a target framework has the type helper of WPF.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The projects, with the results of the second builds, or the error of one that failed.</returns>
    public static async Task<R<IReadOnlyDictionary<string, DesignTimeProject>, ProjectError>> CompleteAsync(
        BuildHostDesignTimeBuildRunner runner,
        ImmutableSortedDictionary<string, string> globalProperties,
        IReadOnlyDictionary<string, DesignTimeProject> projects,
        Func<DesignTimeUnit, bool> keepsXamlTypeHelper,
        CancellationToken cancellationToken)
    {
        var completed = projects.ToDictionary(x => x.Key, x => x.Value, PathComparer);
        var remaining = projects.Values.Where(x => x.Units.Any(unit => unit.MarkupErrors.Count > 0 && unit.ProjectReferences.Count > 0)).Select(x => x.ProjectFilePath).ToHashSet(PathComparer);
        var intermediateRoot = Path.GetFullPath(globalProperties[IntermediateRootProperty]) + Path.DirectorySeparatorChar;
        var secondProperties = globalProperties.SetItem(HasReferencesProperty, "true");
        var writtenPaths = new HashSet<string>(PathComparer);
        while (remaining.Count > 0)
        {
            // A project comes after those that it references, whose own XAML has to be compiled first for their assemblies.
            var next = remaining.Where(x => !GetReferencedProjects(completed, x).Overlaps(remaining)).ToList();
            if (next.Count == 0)
            {
                break;
            }

            remaining.ExceptWith(next);
            var failedUnits = next.SelectMany(x => completed[x].Units).Where(x => x.MarkupErrors.Count > 0).ToList();
            var references = await DesignTimeCompiler.CompileReferencesAsync(completed.Values.SelectMany(x => x.Units).ToList(), failedUnits, keepsXamlTypeHelper, cancellationToken).ConfigureAwait(false);
            foreach (var (unit, image) in references)
            {
                // A project that sets its paths after sva has them in the repository, where nothing is written.
                var path = Path.GetFullPath(unit.TargetPath);
                if (path.StartsWith(intermediateRoot, StringComparison.OrdinalIgnoreCase) && writtenPaths.Add(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await File.WriteAllBytesAsync(path, image.ToArray(), cancellationToken).ConfigureAwait(false);
                }
            }

            foreach (var result in await Task.WhenAll(next.Select(x => runner.RunAsync(new DesignTimeBuildRequest(x, secondProperties), cancellationToken))).ConfigureAwait(false))
            {
                if (!result.TryGet(out var project, out var error))
                {
                    return R.Error(error);
                }

                completed[project.ProjectFilePath] = project;
            }
        }

        return R.Success<IReadOnlyDictionary<string, DesignTimeProject>>(completed);
    }

    private static HashSet<string> GetReferencedProjects(Dictionary<string, DesignTimeProject> projects, string projectFilePath)
    {
        var referencedProjects = new HashSet<string>(PathComparer);
        var queue = new Queue<string>([projectFilePath]);
        while (queue.TryDequeue(out var current))
        {
            foreach (var reference in projects.TryGetValue(current, out var project) ? project.Units.SelectMany(x => x.ProjectReferences) : [])
            {
                if (referencedProjects.Add(reference))
                {
                    queue.Enqueue(reference);
                }
            }
        }

        return referencedProjects;
    }
}
