// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildHostDesignTimeBuildRunner.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildHost;
using Sundew.ChangeAnalysis.Versioning.DesignTime;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Runs design-time builds in the build host.
/// </summary>
internal sealed class BuildHostDesignTimeBuildRunner : IDesignTimeBuildRunner
{
    private readonly BuildHostProcess host;

    /// <summary>
    /// Initializes a new instance of the <see cref="BuildHostDesignTimeBuildRunner"/> class.
    /// </summary>
    /// <param name="host">The build host.</param>
    public BuildHostDesignTimeBuildRunner(BuildHostProcess host)
    {
        this.host = host;
    }

    /// <summary>
    /// Gets how long the design-time build of one project may take.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <inheritdoc/>
    public async Task<R<DesignTimeProject, ProjectError>> RunAsync(DesignTimeBuildRequest request, CancellationToken cancellationToken)
    {
        var hostRequest = new Protocol.DesignTimeBuildRequest(request.ProjectFilePath, request.GlobalProperties.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase));
        if (!(await this.host.SendAsync(Protocol.DesignTimeBuild, hostRequest, this.Timeout, cancellationToken).ConfigureAwait(false)).TryGet(out var response, out var error))
        {
            return R.Error(error);
        }

        if (response.Error != null || response.DesignTimeBuild is not { } build)
        {
            return R.Error(ProjectError._DesignTimeBuildFailed(request.ProjectFilePath, null, response.Error ?? "The build host gave no result."));
        }

        if (build.Errors.Length > 0)
        {
            return R.Error(ProjectError._DesignTimeBuildFailed(request.ProjectFilePath, null, string.Join(Environment.NewLine, build.Errors)));
        }

        if (!build.IsRestored)
        {
            return R.Error(ProjectError._NotRestored(request.ProjectFilePath, build.ProjectAssetsFile));
        }

        var units = new List<DesignTimeUnit>();
        foreach (var framework in build.Frameworks)
        {
            // A framework without compiler arguments, such as of a project that is not C# or compiles nothing, is not compiled, and the API of its package is not compared.
            if (!framework.Succeeded)
            {
                var errors = framework.Errors.Length > 0 ? string.Join(Environment.NewLine, framework.Errors) : "MSBuild reported no error.";
                return R.Error(ProjectError._DesignTimeBuildFailed(request.ProjectFilePath, framework.TargetFramework, errors));
            }

            units.Add(new DesignTimeUnit(
                request.ProjectFilePath,
                framework.ProjectDirectory,
                framework.TargetFramework,
                framework.AssemblyName,
                framework.TargetPath,
                framework.TargetRefPath,
                framework.CscCommandLineArgs.ToValueArray())
            {
                Language = build.Language ?? DesignTimeUnit.CSharp,
                ProjectReferences = framework.ProjectReferences.ToValueArray(),
                PackageReferences = framework.PackageReferences.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase),
                MarkupErrors = framework.MarkupErrors.ToValueArray(),
                CompilerVersion = Version.TryParse(framework.CompilerVersion, out var compilerVersion) ? compilerVersion : null,
            });
        }

        return R.Success(new DesignTimeProject(request.ProjectFilePath, build.ProjectAssetsFile, units.ToValueArray()));
    }
}
