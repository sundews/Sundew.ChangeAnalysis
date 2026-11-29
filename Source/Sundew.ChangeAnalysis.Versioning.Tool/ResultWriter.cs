// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ResultWriter.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Writes the result of a comparison as JSON, for the scripts and the tools that act on the level.
/// </summary>
internal static class ResultWriter
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    /// <summary>
    /// Writes the result to the specified stream.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="arguments">The arguments of the tool.</param>
    /// <param name="results">The packages that were compared with their baseline.</param>
    /// <param name="withoutBaseline">The packages that have no package in the baseline.</param>
    /// <param name="notFound">The packages of the baseline that are not among the packages.</param>
    public static void Write(Stream stream, ToolArguments arguments, IReadOnlyList<PackageResult> results, IReadOnlyList<Package> withoutBaseline, IReadOnlyList<Package> notFound)
    {
        using var writer = new Utf8JsonWriter(stream, WriterOptions);
        writer.WriteStartObject();
        if (results.Count > 0)
        {
            writer.WriteString("level", Format(results.Max(x => x.Comparison.Level)));
        }
        else
        {
            writer.WriteNull("level");
        }

        writer.WriteBoolean("check", arguments.Check);
        writer.WriteString("versionsBelowOne", Format(arguments.VersionsBelowOne));
        writer.WriteStartArray("packages");
        foreach (var result in results)
        {
            WritePackage(writer, result);
        }

        writer.WriteEndArray();
        WritePackages(writer, "packagesWithoutBaseline", withoutBaseline);
        WritePackages(writer, "baselinePackagesNotFound", notFound);
        writer.WriteEndObject();
    }

    private static void WritePackage(Utf8JsonWriter writer, PackageResult result)
    {
        var comparison = result.Comparison;
        writer.WriteStartObject();
        writer.WriteString("id", comparison.Package.Id);
        writer.WriteString("version", comparison.Package.Version.ToNormalizedString());
        writer.WriteString("baseVersion", comparison.BasePackage.Version.ToNormalizedString());
        writer.WriteString("commit", comparison.Package.RepositoryCommit);
        writer.WriteString("baseCommit", comparison.BasePackage.RepositoryCommit);
        writer.WriteString("level", Format(comparison.Level));
        writer.WriteString("requiredLevel", Format(result.RequiredLevel));
        writer.WriteString("declaredLevel", Format(comparison.DeclaredLevel));
        writer.WriteBoolean("isVersionHighEnough", result.IsVersionHighEnough);
        writer.WriteStartArray("otherContracts");
        foreach (var otherContract in Enum.GetValues<OtherContracts>().Where(x => x != OtherContracts.None && comparison.OtherContracts.HasFlag(x)))
        {
            writer.WriteStringValue(otherContract.ToString());
        }

        writer.WriteEndArray();
        writer.WriteStartArray("findings");
        foreach (var finding in comparison.Findings)
        {
            writer.WriteStartObject();
            writer.WriteString("rule", finding.Rule.Id);
            writer.WriteString("level", Format(finding.Level));
            writer.WriteString("subject", finding.Subject);
            writer.WriteString("message", finding.Message);
            if (finding.Assembly != null)
            {
                writer.WriteString("assembly", finding.Assembly);
            }

            writer.WriteStartArray("frameworks");
            foreach (var framework in finding.Frameworks)
            {
                writer.WriteStringValue(framework);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("notes");
        foreach (var note in comparison.Notes)
        {
            writer.WriteStringValue(note);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WritePackages(Utf8JsonWriter writer, string name, IReadOnlyList<Package> packages)
    {
        writer.WriteStartArray(name);
        foreach (var package in packages)
        {
            writer.WriteStartObject();
            writer.WriteString("id", package.Id);
            writer.WriteString("version", package.Version.ToNormalizedString());
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static string Format<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        return value.ToString().ToLowerInvariant();
    }
}
