// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAllConfiguration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using Sundew.Base;

/// <summary>
/// Reads the rules that make every test impacted from the <c>.sia.json</c> file at the root of the repository:
/// <code>
/// {
///   "impactAll": {
///     "paths": [ "Source/Directory.Build.props", "eng/**" ],
///     "projects": [ "Sundew.Base.Primitives" ],
///     "namespaces": [ "Sundew.Base.Reflection" ],
///     "unanalyzed": true
///   }
/// }
/// </code>
/// </summary>
internal static class ImpactAllConfiguration
{
    /// <summary>
    /// The name of the file.
    /// </summary>
    public const string FileName = ".sia.json";

    private const string ImpactAllProperty = "impactAll";
    private const string PathsProperty = "paths";
    private const string ProjectsProperty = "projects";
    private const string NamespacesProperty = "namespaces";
    private const string UnanalyzedProperty = "unanalyzed";
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>
    /// Reads the rules of the file at the specified root of a repository.
    /// </summary>
    /// <param name="rootDirectory">The root directory of the repository, or <c>null</c> when it is not known.</param>
    /// <returns>The rules, none when there is no file, or what is wrong with the file.</returns>
    public static R<ImmutableArray<ImpactAllRule>, string> Read(string? rootDirectory)
    {
        var path = rootDirectory == null ? null : Path.Combine(rootDirectory, FileName);
        if (path == null || !File.Exists(path))
        {
            return R.Success(ImmutableArray<ImpactAllRule>.Empty);
        }

        try
        {
            // The text is read past a byte order mark of UTF-8, UTF-16 or UTF-32, which an editor or a shell may write.
            using var document = JsonDocument.Parse(File.ReadAllText(path), DocumentOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return R.Error($"The file {path} is not a JSON object.");
            }

            if (!root.TryGetProperty(ImpactAllProperty, out var impactAll))
            {
                return R.Success(ImmutableArray<ImpactAllRule>.Empty);
            }

            if (impactAll.ValueKind != JsonValueKind.Object)
            {
                return R.Error($"'{ImpactAllProperty}' of {path} is not an object.");
            }

            var rules = ImmutableArray.CreateBuilder<ImpactAllRule>();
            foreach (var property in impactAll.EnumerateObject())
            {
                var kind = property.Name switch
                {
                    PathsProperty => ImpactAllRuleKind.Path,
                    ProjectsProperty => ImpactAllRuleKind.Project,
                    NamespacesProperty => ImpactAllRuleKind.Namespace,
                    UnanalyzedProperty => ImpactAllRuleKind.Unanalyzed,
                    _ => (ImpactAllRuleKind?)null,
                };
                switch (kind)
                {
                    case null:
                        return R.Error($"'{ImpactAllProperty}.{property.Name}' of {path} is not known: the rules are {PathsProperty}, {ProjectsProperty}, {NamespacesProperty} and {UnanalyzedProperty}.");
                    case ImpactAllRuleKind.Unanalyzed:
                        if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            return R.Error($"'{ImpactAllProperty}.{UnanalyzedProperty}' of {path} is not true or false.");
                        }

                        if (property.Value.GetBoolean())
                        {
                            rules.Add(new ImpactAllRule(ImpactAllRuleKind.Unanalyzed, string.Empty, FileName));
                        }

                        break;
                    default:
                        if (property.Value.ValueKind != JsonValueKind.Array)
                        {
                            return R.Error($"'{ImpactAllProperty}.{property.Name}' of {path} is not an array of patterns.");
                        }

                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                            {
                                return R.Error($"'{ImpactAllProperty}.{property.Name}' of {path} has an item that is not a pattern.");
                            }

                            rules.Add(new ImpactAllRule(kind.Value, item.GetString()!.Trim(), FileName));
                        }

                        break;
                }
            }

            return R.Success(rules.ToImmutable());
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return R.Error($"The file {path} could not be read: {exception.Message}");
        }
    }
}
