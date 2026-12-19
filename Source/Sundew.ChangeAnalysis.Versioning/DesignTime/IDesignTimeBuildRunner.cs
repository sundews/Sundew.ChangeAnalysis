// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IDesignTimeBuildRunner.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// Runs the design-time build of a project, which gives the arguments of the compiler for each of its target frameworks without running the compiler.
/// </summary>
public interface IDesignTimeBuildRunner
{
    /// <summary>
    /// Runs a design-time build.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The project, or why it could not be built, such as <see cref="ProjectError.NotRestored"/>.</returns>
    Task<R<DesignTimeProject, ProjectError>> RunAsync(DesignTimeBuildRequest request, CancellationToken cancellationToken);
}
