// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ResultWriter.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Writes the result of an analysis as JSON, for the scripts and the tools that decide what to run.
/// </summary>
internal static class ResultWriter
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    /// <summary>
    /// Writes the result to the specified stream.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="arguments">The arguments of the tool.</param>
    /// <param name="assemblyName">The name of the assembly whose entry points are reported, or <c>null</c> for those of all projects.</param>
    /// <param name="entryPointPlugin">The plugin of the entry points, which says how they are run.</param>
    /// <param name="result">The result of the analysis.</param>
    /// <param name="entryPoints">The entry points that are reported.</param>
    /// <param name="impactedEntryPoints">The impacted entry points that are reported.</param>
    /// <param name="impactAllMatch">The rule that a change matched, which makes every entry point impacted, or <c>null</c>.</param>
    public static void Write(
        Stream stream,
        ToolArguments arguments,
        string? assemblyName,
        IEntryPointPlugin entryPointPlugin,
        ImpactAnalysisResult result,
        IReadOnlyList<EntryPoint> entryPoints,
        IReadOnlyList<ImpactedEntryPoint> impactedEntryPoints,
        ImpactAllMatch? impactAllMatch = null)
    {
        using var writer = new Utf8JsonWriter(stream, WriterOptions);
        writer.WriteStartObject();
        if (assemblyName != null)
        {
            writer.WriteString("assembly", assemblyName);
        }

        writer.WriteString("since", arguments.Since);
        writer.WriteNumber("entryPoints", entryPoints.Count);
        WriteEverything(writer, impactAllMatch);

        writer.WriteStartArray("impactedEntryPoints");
        foreach (var impactedEntryPoint in impactedEntryPoints)
        {
            WriteImpactedEntryPoint(writer, entryPointPlugin, impactedEntryPoint);
        }

        writer.WriteEndArray();

        // A runner may take one filter for each run, so these are the runs that run exactly the impacted entry points, or all of them when a rule matched and the runner has no filter that selects every one.
        var filters = impactAllMatch != null && entryPointPlugin.GetFilterOfAll(assemblyName) is { } filterOfAssembly
            ? [filterOfAssembly]
            : OutputFilters.Get(entryPointPlugin.GetFilters(impactAllMatch == null ? impactedEntryPoints.Select(x => x.EntryPoint).ToArray() : entryPoints), entryPointPlugin, assemblyName);
        writer.WriteStartArray("filters");
        foreach (var filter in filters)
        {
            writer.WriteStringValue(filter);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("affectedSymbols");
        foreach (var affectedSymbol in result.AffectedSymbols)
        {
            writer.WriteStartObject();
            writer.WriteString("symbol", affectedSymbol.Symbol.Name);
            writer.WriteString("kind", affectedSymbol.Symbol.Kind.ToString());
            writer.WriteString("change", affectedSymbol.Change.ToString());
            writer.WriteString("file", affectedSymbol.FilePath);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("unanalyzedChanges");
        foreach (var unanalyzedChange in result.UnanalyzedChanges)
        {
            writer.WriteStringValue(unanalyzedChange.Path);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    /// Writes the result of a rule that a change matched, which the tool finds before it analyzes the changes, so that the result has no entry points, changed declarations and changes it could not analyze.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="arguments">The arguments of the tool.</param>
    /// <param name="assemblyName">The name of the assembly whose entry points are run, or <c>null</c> when it is not known.</param>
    /// <param name="filterOfAll">The filter that selects every entry point.</param>
    /// <param name="impactAllMatch">The rule that a change matched.</param>
    public static void WriteImpactAll(Stream stream, ToolArguments arguments, string? assemblyName, string filterOfAll, ImpactAllMatch impactAllMatch)
    {
        using var writer = new Utf8JsonWriter(stream, WriterOptions);
        writer.WriteStartObject();
        if (assemblyName != null)
        {
            writer.WriteString("assembly", assemblyName);
        }

        writer.WriteString("since", arguments.Since);
        writer.WriteNull("entryPoints");
        WriteEverything(writer, impactAllMatch);
        writer.WriteStartArray("impactedEntryPoints");
        writer.WriteEndArray();
        writer.WriteStartArray("filters");
        writer.WriteStringValue(filterOfAll);
        writer.WriteEndArray();
        writer.WriteStartArray("affectedSymbols");
        writer.WriteEndArray();
        writer.WriteStartArray("unanalyzedChanges");
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteEverything(Utf8JsonWriter writer, ImpactAllMatch? impactAllMatch)
    {
        if (impactAllMatch == null)
        {
            writer.WriteNull("everything");
            return;
        }

        // A rule that a change matched makes every entry point impacted, whatever the analysis found.
        writer.WriteStartObject("everything");
        writer.WriteString("rule", impactAllMatch.Rule.ToString());
        writer.WriteString("origin", impactAllMatch.Rule.Origin);
        writer.WriteString("subject", impactAllMatch.Subject);
        if (impactAllMatch.Project != null)
        {
            writer.WriteString("project", impactAllMatch.Project);
        }

        writer.WriteEndObject();
    }

    private static void WriteImpactedEntryPoint(Utf8JsonWriter writer, IEntryPointPlugin entryPointPlugin, ImpactedEntryPoint impactedEntryPoint)
    {
        var entryPoint = impactedEntryPoint.EntryPoint;
        writer.WriteStartObject();
        writer.WriteString("name", entryPoint.Name);
        writer.WriteString("kind", entryPoint is GenericEntryPoint genericEntryPoint ? genericEntryPoint.Kind : entryPointPlugin.EntryPointProvider.Kind);
        writer.WriteString("assembly", entryPoint.Assembly);
        writer.WriteString("symbol", entryPoint.Symbol.Id);
        writer.WriteString("filter", entryPointPlugin.GetFilter(entryPoint));

        writer.WriteStartArray("path");
        foreach (var step in impactedEntryPoint.Path)
        {
            writer.WriteStartObject();
            writer.WriteString("symbol", step.Symbol.Name);
            writer.WriteString("kind", step.Symbol.Kind.ToString());
            switch (step.Cause)
            {
                case ImpactCause.Changed changed:
                    writer.WriteString("cause", nameof(ImpactCause.Changed));
                    writer.WriteString("change", changed.Change.ToString());
                    writer.WriteString("file", changed.FilePath);
                    break;
                case ImpactCause.Reference:
                    writer.WriteString("cause", nameof(ImpactCause.Reference));
                    break;
                case ImpactCause.Implementation:
                    writer.WriteString("cause", nameof(ImpactCause.Implementation));
                    break;
                case ImpactCause.Member:
                    writer.WriteString("cause", nameof(ImpactCause.Member));
                    break;
                case ImpactCause.Dependency:
                    writer.WriteString("cause", nameof(ImpactCause.Dependency));
                    break;
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
