// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RestoreCheck.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Checks that the restore of a project is that of the project as it is: the packages that it references directly have the versions in the assets file that the restore wrote.
/// A build with an assets file whose versions differ would use other packages than the project says. Packages that are referenced through others, and pinned versions, are not checked.
/// </summary>
public static class RestoreCheck
{
    /// <summary>
    /// Checks the restore of a project.
    /// </summary>
    /// <param name="project">The project, as its design-time build gave it.</param>
    /// <returns>The project, or why its restore is not that of the project, see <see cref="ProjectError.NotRestored"/> and <see cref="ProjectError.StaleRestore"/>.</returns>
    public static R<DesignTimeProject, ProjectError> Check(DesignTimeProject project)
    {
        if (project.ProjectAssetsFile == null || !File.Exists(project.ProjectAssetsFile))
        {
            return R.Error(ProjectError._NotRestored(project.ProjectFilePath, project.ProjectAssetsFile));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllBytes(project.ProjectAssetsFile));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return R.Error(ProjectError._NotRestored(project.ProjectFilePath, project.ProjectAssetsFile));
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("project", out var assetsProject) || !assetsProject.TryGetProperty("frameworks", out var frameworks) || frameworks.ValueKind != JsonValueKind.Object)
            {
                return R.Success(project);
            }

            foreach (var unit in project.Units)
            {
                var framework = frameworks.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, unit.TargetFramework, StringComparison.OrdinalIgnoreCase));
                if (framework.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var dependencies = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                if (framework.Value.TryGetProperty("dependencies", out var dependenciesElement) && dependenciesElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var dependency in dependenciesElement.EnumerateObject())
                    {
                        dependencies[dependency.Name] = dependency.Value.ValueKind == JsonValueKind.Object && dependency.Value.TryGetProperty("version", out var version) ? version.GetString() : null;
                    }
                }

                foreach (var (id, versions) in unit.PackageReferences.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                {
                    if (!VersionRange.TryParse(versions, out var expected))
                    {
                        continue;
                    }

                    dependencies.TryGetValue(id, out var found);
                    if (found == null || !VersionRange.TryParse(found, out var foundRange) || !foundRange.Equals(expected))
                    {
                        return R.Error(ProjectError._StaleRestore(project.ProjectFilePath, unit.TargetFramework, id, expected.ToNormalizedString(), found == null ? null : VersionRange.TryParse(found, out var parsed) ? parsed.ToNormalizedString() : found));
                    }
                }
            }
        }

        return R.Success(project);
    }
}
