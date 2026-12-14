// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IProjectEvaluationRunner.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;

/// <summary>
/// Runs MSBuild to evaluate a project, without restoring or building it: <see cref="DotnetProjectEvaluationRunner"/> runs the .NET SDK, and a test can give what MSBuild would.
/// </summary>
public interface IProjectEvaluationRunner
{
    /// <summary>
    /// Evaluates a project.
    /// </summary>
    /// <param name="request">What to evaluate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What MSBuild wrote and its exit code, or why it could not be run.</returns>
    Task<R<ProjectEvaluationOutput, ProjectError>> RunAsync(ProjectEvaluationRequest request, CancellationToken cancellationToken);
}
