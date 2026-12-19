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
/// </summary>
internal sealed class CollectingLogger : ILogger
{
    private readonly ConcurrentDictionary<int, ConcurrentQueue<string>> errors = new();

    /// <inheritdoc/>
    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;

    /// <inheritdoc/>
    public string? Parameters { get; set; }

    /// <inheritdoc/>
    public void Initialize(IEventSource eventSource)
    {
        eventSource.ErrorRaised += (_, error) =>
        {
            var submissionId = error.BuildEventContext?.SubmissionId ?? BuildEventContext.InvalidSubmissionId;
            var location = string.IsNullOrEmpty(error.File) ? string.Empty : $"{error.File}({error.LineNumber},{error.ColumnNumber}): ";
            var project = string.IsNullOrEmpty(error.ProjectFile) || string.Equals(error.ProjectFile, error.File, System.StringComparison.OrdinalIgnoreCase) ? string.Empty : $" [{error.ProjectFile}]";
            this.errors.GetOrAdd(submissionId, _ => new ConcurrentQueue<string>()).Enqueue($"{location}error {error.Code}: {error.Message}{project}");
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

    /// <inheritdoc/>
    public void Shutdown()
    {
    }
}
