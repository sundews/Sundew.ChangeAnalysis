// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectEvaluator.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Evaluates projects with MSBuild, without restoring or building them, for what their packages would be: first each project as a whole, which tells whether it is packed and for which frameworks,
/// and then, for a project that is packed and for a project that a packed .NET tool brings along, each of its target frameworks, which tells what a build for it compiles, references and packs.
/// The projects that they reference are evaluated as well, since a reference to a packed project is a dependency on its package.
/// The evaluations run in parallel, and the extensions that a restore writes to the obj folder are not imported, so that a project evaluates the same with or without a restore.
/// </summary>
public sealed class ProjectEvaluator
{
    /// <summary>
    /// The target of the SDK that tells the packages that a framework prunes, which NuGet leaves out of the dependencies of a package, such as a package that the framework has a newer version of.
    /// It only reads what the SDK knows, and runs for the evaluation of each target framework of a project that is packed.
    /// </summary>
    public const string PruningTarget = "AddPrunePackageReferences";

    /// <summary>
    /// The items that the pruning target gives.
    /// </summary>
    public const string PruningItem = "PrunePackageReference";

    /// <summary>
    /// The properties that are evaluated: those that tell whether and how a project is packed, those of the metadata of its package, and those that its source files are parsed with.
    /// </summary>
    public static readonly ValueArray<string> Properties = new[]
    {
        "IsPackable", "IsTestProject", "PackageId", "AssemblyName", "TargetFramework", "TargetFrameworks", "Version", "PackageVersion", "PackAsTool", "ToolCommandName",
        "GenerateDocumentationFile", "DocumentationFile", "IncludeBuildOutput", "SuppressDependenciesWhenPacking", "DevelopmentDependency",
        "PackageReadmeFile", "PackageIcon", "PackageLicenseFile", "PackageLicenseExpression", "PackageLicenseUrl", "PackageRequireLicenseAcceptance",
        "Authors", "Description", "Title", "Copyright", "PackageTags", "PackageProjectUrl", "PackageReleaseNotes", "RepositoryUrl", "RepositoryType", "RepositoryBranch",
        "PackageType", "Serviceable", "DefineConstants", "LangVersion", "Nullable", "OutputType",
        "DisableImplicitFrameworkDefines", "TargetPlatformIdentifier", "TargetPlatformVersion", "EffectiveTargetPlatformVersion", "RestoreEnablePackagePruning", "RestorePackagePruningDefault",
    }.ToValueArray();

    /// <summary>
    /// The items that are evaluated: the source files, the references, the files that may be packed, and the versions of platforms that the SDK defines preprocessor symbols for.
    /// </summary>
    public static readonly ValueArray<string> Items = new[] { "Compile", "PackageReference", "PackageVersion", "ProjectReference", "FrameworkReference", "None", "Content", "SdkSupportedTargetPlatformVersion" }.ToValueArray();

    private static readonly ImmutableSortedDictionary<string, string> GlobalProperties = new Dictionary<string, string>
    {
        // A package is built in Release, and what a restore writes is left out on both sides, so that the projects of a commit that was never restored evaluate as those that were.
        ["Configuration"] = "Release",
        ["ImportProjectExtensionProps"] = "false",
        ["ImportProjectExtensionTargets"] = "false",
    }.ToImmutableSortedDictionary(StringComparer.Ordinal);

    private readonly IProjectEvaluationRunner runner;
    private readonly int maximumParallelism;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectEvaluator"/> class.
    /// </summary>
    /// <param name="runner">What runs MSBuild.</param>
    /// <param name="maximumParallelism">How many evaluations may run at the same time, or <c>null</c> for the number of processors.</param>
    public ProjectEvaluator(IProjectEvaluationRunner runner, int? maximumParallelism = null)
    {
        this.runner = runner;
        this.maximumParallelism = Math.Max(1, maximumParallelism ?? Environment.ProcessorCount);
    }

    /// <summary>
    /// Evaluates the specified projects and those they reference.
    /// </summary>
    /// <param name="projectFilePaths">The full paths of the project files.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The projects, those that were given first, each ordered by its path, or the first evaluation that failed.</returns>
    public async Task<R<ValueArray<EvaluatedProject>, ProjectError>> EvaluateAsync(IEnumerable<string> projectFilePaths, CancellationToken cancellationToken = default)
    {
        var pathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var given = projectFilePaths.Distinct(pathComparer).ToList();
        var projects = new Dictionary<string, EvaluatedProject>(pathComparer);
        var broughtByTools = new HashSet<string>(pathComparer);
        var known = new List<string>(given);
        using var gate = new SemaphoreSlim(this.maximumParallelism);
        while (true)
        {
            // The projects as a whole, then the frameworks of those that need them, then the projects that they reference, until no new project or need turns up.
            var unevaluated = known.Where(x => !projects.ContainsKey(x)).Distinct(pathComparer).ToList();
            var wholeResults = await Task.WhenAll(unevaluated.Select(x => this.EvaluateAsync(x, null, gate, cancellationToken))).ConfigureAwait(false);
            foreach (var result in wholeResults)
            {
                if (!result.TryGet(out var evaluation, out var error))
                {
                    return R.Error(error);
                }

                var project = ToProject(evaluation.ProjectFilePath, evaluation.Document);
                projects[project.ProjectFilePath] = project with { IsGiven = given.Contains(project.ProjectFilePath, pathComparer) };
            }

            // A project that is given and packed is evaluated for its only target framework as well, for the packages that the framework prunes.
            var needingFrameworks = projects.Values.Where(x => x.Frameworks.Count == 0 && (x.IsPackable || broughtByTools.Contains(x.ProjectFilePath)) && x.TargetFrameworks.Count > 0).ToList();
            var frameworkRequests = needingFrameworks
                .Where(x => x.IsMultiTargeting || (x.IsGiven && x.IsPackable))
                .SelectMany(project => project.TargetFrameworks.Select(targetFramework => (Project: project, TargetFramework: targetFramework)))
                .ToList();
            var frameworkResults = await Task.WhenAll(frameworkRequests.Select(x => this.EvaluateAsync(x.Project.ProjectFilePath, x.TargetFramework, gate, cancellationToken))).ConfigureAwait(false);
            var frameworks = new Dictionary<string, List<EvaluatedFramework>>(pathComparer);
            for (var index = 0; index < frameworkRequests.Count; index++)
            {
                if (!frameworkResults[index].TryGet(out var evaluation, out var error))
                {
                    return R.Error(error);
                }

                var (project, targetFramework) = frameworkRequests[index];
                (frameworks.TryGetValue(project.ProjectFilePath, out var list) ? list : frameworks[project.ProjectFilePath] = []).Add(ToFramework(targetFramework, evaluation.Document) with { IsPruningKnown = evaluation.IsPruningKnown });
            }

            foreach (var project in needingFrameworks)
            {
                // A project with one target framework was evaluated for it already as a whole.
                var projectFrameworks = frameworks.TryGetValue(project.ProjectFilePath, out var evaluatedFrameworks)
                    ? project.TargetFrameworks.Select(x => evaluatedFrameworks.First(framework => string.Equals(framework.TargetFramework, x, StringComparison.OrdinalIgnoreCase))).ToValueArray()
                    : new[] { project.WholeFramework! with { IsPruningKnown = false } }.ToValueArray();
                projects[project.ProjectFilePath] = project with { Frameworks = projectFrameworks, WholeFramework = null };
            }

            // A .NET tool brings along the projects it references, and the projects that they reference, whose sources are therefore those of the tool as well.
            var isGrowing = false;
            foreach (var project in projects.Values.Where(x => x.Frameworks.Count > 0).ToList())
            {
                var bringsAlong = (project.IsPackable && project.IsTool) || broughtByTools.Contains(project.ProjectFilePath);
                foreach (var reference in project.Frameworks.SelectMany(x => x.GetItems("ProjectReference")).Where(x => !x.IsFalse("ReferenceOutputAssembly")).Select(x => x.FullPath).Distinct(pathComparer))
                {
                    if (!projects.ContainsKey(reference) && !known.Contains(reference, pathComparer) && System.IO.File.Exists(reference))
                    {
                        known.Add(reference);
                        isGrowing = true;
                    }

                    if (bringsAlong && broughtByTools.Add(reference))
                    {
                        isGrowing = true;
                    }
                }
            }

            if (!isGrowing && known.All(projects.ContainsKey))
            {
                break;
            }
        }

        return R.Success(projects.Values
            .Select(x => x with { WholeFramework = null })
            .OrderBy(x => x.IsGiven ? 0 : 1)
            .ThenBy(x => x.ProjectFilePath, StringComparer.Ordinal)
            .ToValueArray());
    }

    private static EvaluatedProject ToProject(string projectFilePath, JsonDocument document)
    {
        using (document)
        {
            var properties = ReadProperties(document.RootElement);
            var items = ReadItems(document.RootElement);
            var framework = properties.TryGetValue("TargetFramework", out var targetFramework) && !string.IsNullOrWhiteSpace(targetFramework) && string.IsNullOrWhiteSpace(properties.GetValueOrDefault("TargetFrameworks"))
                ? new EvaluatedFramework(targetFramework.Trim(), properties, items)
                : null;

            // The packages of a test platform make a project a test project in the props that a restore imports, which are not imported here.
            var referencesTestPlatform = items.TryGetValue("PackageReference", out var packageReferences)
                && packageReferences.Any(x => EvaluatedProject.TestPlatformPackageIds.Contains(x.Identity, StringComparer.OrdinalIgnoreCase));
            return new EvaluatedProject(projectFilePath, properties, ValueArray<EvaluatedFramework>.Empty) { WholeFramework = framework, ReferencesTestPlatform = referencesTestPlatform };
        }
    }

    private static EvaluatedFramework ToFramework(string targetFramework, JsonDocument document)
    {
        using (document)
        {
            return new EvaluatedFramework(targetFramework, ReadProperties(document.RootElement), ReadItems(document.RootElement));
        }
    }

    private static ImmutableDictionary<string, string> ReadProperties(JsonElement root)
    {
        var properties = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("Properties", out var propertiesElement) && propertiesElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in propertiesElement.EnumerateObject())
            {
                properties[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.ToString();
            }
        }

        return properties.ToImmutable();
    }

    private static ImmutableDictionary<string, ValueArray<EvaluatedItem>> ReadItems(JsonElement root)
    {
        var items = ImmutableDictionary.CreateBuilder<string, ValueArray<EvaluatedItem>>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("Items", out var itemsElement) && itemsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var itemType in itemsElement.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Array))
            {
                items[itemType.Name] = itemType.Value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(ReadItem).ToValueArray();
            }
        }

        return items.ToImmutable();
    }

    private static EvaluatedItem ReadItem(JsonElement element)
    {
        var metadata = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            metadata[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.ToString();
        }

        return new EvaluatedItem(metadata.GetValueOrDefault("Identity") ?? string.Empty, metadata.ToImmutable());
    }

    private static JsonDocument? Parse(string output)
    {
        // MSBuild writes the properties and items as one JSON object, which nothing else is written around unless it failed.
        var start = output.IndexOf('{', StringComparison.Ordinal);
        var end = output.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(output.AsMemory(start, end - start + 1));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<R<(string ProjectFilePath, JsonDocument Document, bool IsPruningKnown), ProjectError>> EvaluateAsync(string projectFilePath, string? targetFramework, SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        // A framework is evaluated with the target that tells the packages that it prunes, and again without it when the target fails, such as for a framework whose packs are not installed,
        // in which case what it prunes is not known.
        var globalProperties = targetFramework == null ? GlobalProperties : GlobalProperties.SetItem("TargetFramework", targetFramework);
        var request = new ProjectEvaluationRequest(projectFilePath, Properties, Items, globalProperties);
        if (targetFramework != null
            && await this.RunAsync(request with { Items = Items.Add(PruningItem), Targets = new[] { PruningTarget }.ToValueArray() }, gate, cancellationToken).ConfigureAwait(false) is { IsSuccess: true } prunedResult
            && prunedResult.Value.ExitCode == 0
            && Parse(prunedResult.Value.Output) is { } prunedDocument)
        {
            return R.Success((projectFilePath, prunedDocument, true));
        }

        var result = await this.RunAsync(request, gate, cancellationToken).ConfigureAwait(false);
        if (!result.TryGet(out var output, out var error))
        {
            return R.Error(error);
        }

        if (output.ExitCode != 0 || Parse(output.Output) is not { } document)
        {
            return R.Error(ProjectError._EvaluationFailed(projectFilePath, targetFramework, output.ExitCode, string.Join(Environment.NewLine, new[] { output.Output.Trim(), output.Error.Trim() }.Where(x => x.Length > 0))));
        }

        return R.Success((projectFilePath, document, false));
    }

    private async Task<R<ProjectEvaluationOutput, ProjectError>> RunAsync(ProjectEvaluationRequest request, SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}
