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
    /// <param name="sourceContext">What the changes of the sources gave, or <c>null</c> when they were not compared.</param>
    /// <param name="repositoryLevel">The level of all packages and the bump they need, or <c>null</c> when no package was compared.</param>
    /// <param name="projectContext">What the evaluation of the projects gave, or <c>null</c> when they were not evaluated.</param>
    public static void Write(Stream stream, ToolArguments arguments, IReadOnlyList<PackageResult> results, IReadOnlyList<Package> withoutBaseline, IReadOnlyList<Package> notFound, SourceContext? sourceContext, RepositoryLevel? repositoryLevel, ProjectContext? projectContext)
    {
        using var writer = new Utf8JsonWriter(stream, WriterOptions);
        writer.WriteStartObject();
        if (repositoryLevel != null)
        {
            writer.WriteString("level", Format(repositoryLevel.Level));
            writer.WriteString("bump", Format(repositoryLevel.Bump));
        }
        else
        {
            writer.WriteNull("level");
            writer.WriteNull("bump");
        }

        // The maximum that --max-bump gives, and whether the bump is at most that, which it is without a maximum and without a bump, so that a script need not compare the two.
        writer.WriteString("maxBump", arguments.MaxBump is { } maxBump ? Format(maxBump) : null);
        writer.WriteBoolean("bumpAllowed", repositoryLevel == null || arguments.IsBumpAllowed(repositoryLevel.Bump));

        writer.WriteString("versionsBelowOne", Format(arguments.VersionsBelowOne));
        if (projectContext != null)
        {
            // A prediction is made from the projects before the build, and the version that a build is given is the one of the base raised by the bump.
            writer.WriteBoolean("prediction", projectContext.IsPrediction);
            writer.WriteString("baseVersion", projectContext.BaseVersion?.ToNormalizedString());
            if (projectContext.IsPrediction)
            {
                writer.WriteString("declaredLevel", Format(projectContext.DeclaredLevel));
            }
            else
            {
                writer.WriteNull("declaredLevel");
            }

            if (projectContext.Sdk is { } sdk)
            {
                // The SDK whose MSBuild gave the compiler arguments of the projects that were compiled.
                writer.WriteStartObject("sdk");
                writer.WriteString("version", sdk.Version);
                writer.WriteString("msbuild", sdk.MSBuildVersion);
                writer.WriteString("compiler", sdk.CompilerVersion);
                writer.WriteEndObject();
            }
        }

        if (sourceContext != null)
        {
            writer.WriteStartObject("base");
            writer.WriteString("name", sourceContext.Base?.Name);
            writer.WriteString("commit", sourceContext.Base?.Id);
            writer.WriteEndObject();
        }

        writer.WriteStartArray("packages");
        foreach (var result in results)
        {
            WritePackage(writer, result, projectContext);
        }

        writer.WriteEndArray();
        WritePackages(writer, "packagesWithoutBaseline", withoutBaseline, package => repositoryLevel?.IsAdded(package) == true ? VersioningRules.PackageAdded : null);
        WritePackages(writer, "baselinePackagesNotFound", notFound, _ => null);
        if (projectContext != null)
        {
            writer.WriteStartArray("removedPackages");
            foreach (var package in projectContext.Removed)
            {
                writer.WriteStartObject();
                writer.WriteString("id", package.Id);
                writer.WriteString("version", package.Version.ToNormalizedString());
                writer.WriteString("rule", VersioningRules.PackageRemoved.Id);
                writer.WriteString("level", Format(VersioningRules.PackageRemoved.Level));
                writer.WriteString("reason", package.Reason);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        if (sourceContext != null)
        {
            WriteStrings(writer, "unshippedFiles", sourceContext.Comparison.UnshippedFiles);
            WriteStrings(writer, "unanalyzedFiles", sourceContext.Comparison.UnanalyzedFiles);
            WriteStrings(writer, "notes", sourceContext.Comparison.Notes);
        }

        writer.WriteEndObject();
    }

    private static void WritePackage(Utf8JsonWriter writer, PackageResult result, ProjectContext? projectContext)
    {
        var comparison = result.Comparison;
        writer.WriteStartObject();
        writer.WriteString("id", comparison.Package.Id);
        writer.WriteString("version", comparison.Package.Version.ToNormalizedString());
        writer.WriteString("base", comparison.Package.IsFromProject ? "project" : comparison.IsSourceBase ? "sources" : "package");
        writer.WriteString("baseVersion", comparison.IsBaseVersionKnown ? comparison.BasePackage.Version.ToNormalizedString() : null);
        writer.WriteString("commit", comparison.Package.RepositoryCommit);
        writer.WriteString("baseCommit", comparison.BasePackage.RepositoryCommit);
        writer.WriteString("level", Format(comparison.Level));
        writer.WriteString("bump", Format(result.RequiredLevel));

        // A package that was made from its project has its public API compared with the package of the release when it was compiled, or with its project at the base compiled as well,
        // and otherwise the declarations that changed may have changed it.
        writer.WriteBoolean("apiCompared", comparison.IsApiCompared);
        writer.WriteString("apiBase", comparison.ApiBasePackage != null ? "package" : projectContext?.ComparesApiWithSources == true && comparison.IsApiCompared && comparison.Package.Frameworks.Count > 0 ? "sources" : null);
        writer.WriteString("apiNote", comparison.ApiNote);
        if (comparison.Package.IsFromProject && !comparison.IsApiCompared)
        {
            WriteStrings(writer, "changedDeclarations", result.ChangedDeclarations);
        }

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
            if (finding.Location != null)
            {
                writer.WriteStartObject("location");
                writer.WriteString("path", finding.Location.Path);
                writer.WriteNumber("line", finding.Location.Line);
                writer.WriteBoolean("isBeforeChange", finding.Location.IsBeforeChange);
                writer.WriteEndObject();
            }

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

    private static void WritePackages(Utf8JsonWriter writer, string name, IReadOnlyList<Package> packages, Func<Package, VersioningRule?> getRule)
    {
        writer.WriteStartArray(name);
        foreach (var package in packages)
        {
            writer.WriteStartObject();
            writer.WriteString("id", package.Id);
            writer.WriteString("version", package.Version.ToNormalizedString());
            if (getRule(package) is { } rule)
            {
                writer.WriteString("rule", rule.Id);
                writer.WriteString("level", Format(rule.Level));
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static string Format<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        return value.ToString().ToLowerInvariant();
    }
}
