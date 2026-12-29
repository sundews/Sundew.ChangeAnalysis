// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CollectingLogger.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildHost;

using System.Collections.Concurrent;
using System.Linq;
using Microsoft.Build.Framework;

/// <summary>
/// Collects the errors of the builds by the submission they belong to, so that each request gets the errors of its own builds, and those of the projects that they called into.
/// A design-time build goes on when the markup compiler of WPF fails, whose errors MSBuild then logs as warnings, so these are collected on their own.
/// </summary>
internal sealed class CollectingLogger : ILogger
{
    private const string MarkupTask = "MarkupCompilePass1";
    private const string MarkupCodePrefix = "MC";

    private readonly ConcurrentDictionary<int, ConcurrentQueue<string>> errors = new();
    private readonly ConcurrentDictionary<int, ConcurrentQueue<string>> markupWarnings = new();
    private readonly ConcurrentDictionary<int, bool> markupFailures = new();

    /// <inheritdoc/>
    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;

    /// <inheritdoc/>
    public string? Parameters { get; set; }

    /// <inheritdoc/>
    public void Initialize(IEventSource eventSource)
    {
        eventSource.ErrorRaised += (_, error) =>
        {
            var submissionId = GetSubmissionId(error);
            var location = string.IsNullOrEmpty(error.File) ? string.Empty : $"{error.File}({error.LineNumber},{error.ColumnNumber}): ";
            var project = string.IsNullOrEmpty(error.ProjectFile) || string.Equals(error.ProjectFile, error.File, System.StringComparison.OrdinalIgnoreCase) ? string.Empty : $" [{error.ProjectFile}]";
            this.errors.GetOrAdd(submissionId, _ => new ConcurrentQueue<string>()).Enqueue($"{location}error {error.Code}: {error.Message}{project}");
        };
        eventSource.WarningRaised += (_, warning) =>
        {
            if (warning.Code?.StartsWith(MarkupCodePrefix, System.StringComparison.Ordinal) == true)
            {
                var location = string.IsNullOrEmpty(warning.File) ? string.Empty : $"{warning.File}({warning.LineNumber},{warning.ColumnNumber}): ";
                this.markupWarnings.GetOrAdd(GetSubmissionId(warning), _ => new ConcurrentQueue<string>()).Enqueue($"{location}{warning.Code}: {warning.Message}");
            }
        };
        eventSource.TaskFinished += (_, task) =>
        {
            if (!task.Succeeded && task.TaskName == MarkupTask)
            {
                this.markupFailures[GetSubmissionId(task)] = true;
            }
        };
    }

    /// <summary>
    /// Takes the errors of a submission.
    /// </summary>
    /// <param name="submissionId">The id of the submission.</param>
    /// <returns>The errors, in the order they were logged.</returns>
    public string[] TakeErrors(int submissionId)
    {
        return this.errors.TryRemove(submissionId, out var queue) ? queue.Distinct().ToArray() : [];
    }

    /// <summary>
    /// Takes what the markup compiler of WPF reported in a submission when it failed.
    /// </summary>
    /// <param name="submissionId">The id of the submission.</param>
    /// <returns>The errors, in the order they were logged, or none when it did not fail.</returns>
    public string[] TakeMarkupErrors(int submissionId)
    {
        var warnings = this.markupWarnings.TryRemove(submissionId, out var queue) ? queue.Distinct().ToArray() : [];
        if (!this.markupFailures.TryRemove(submissionId, out _))
        {
            return [];
        }

        return warnings.Length > 0 ? warnings : ["The markup compiler failed without an error."];
    }

    /// <inheritdoc/>
    public void Shutdown()
    {
    }

    private static int GetSubmissionId(BuildEventArgs buildEvent)
    {
        return buildEvent.BuildEventContext?.SubmissionId ?? BuildEventContext.InvalidSubmissionId;
    }
}
