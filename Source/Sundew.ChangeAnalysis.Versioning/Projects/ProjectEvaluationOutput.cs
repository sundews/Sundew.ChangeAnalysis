// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectEvaluationOutput.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

/// <summary>
/// What a run of MSBuild that evaluated a project gave.
/// </summary>
/// <param name="ExitCode">The exit code, which is zero when the project was evaluated.</param>
/// <param name="Output">The standard output: the properties and items as JSON, or the errors.</param>
/// <param name="Error">The standard error.</param>
public sealed record ProjectEvaluationOutput(int ExitCode, string Output, string Error);
