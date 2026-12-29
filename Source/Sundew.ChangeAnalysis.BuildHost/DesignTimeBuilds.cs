// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeBuilds.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildHost;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Evaluation.Context;
using Microsoft.Build.Exceptions;
using Microsoft.Build.Execution;

/// <summary>
/// Runs the design-time builds of projects: the target <c>Compile</c> of each target framework, which with the global properties of sva gives the arguments of the compiler without running it.
/// </summary>
internal sealed class DesignTimeBuilds
{
    /// <summary>
    /// The global property that holds the file that sva imports in Microsoft.Common.props, which puts sva's files in front of those that a project and its packages import before the targets.
    /// </summary>
    public const string CustomBeforeMicrosoftCommonProps = "CustomBeforeMicrosoftCommonProps";

    /// <summary>
    /// The global property that holds the file that the project itself imports there, which sva's file imports in turn.
    /// </summary>
    public const string ChainedCustomBeforeMicrosoftCommonProps = "SvaChainedCustomBeforeMicrosoftCommonProps";

    // What the project sets without the files of sva, which are set already when its content is evaluated, so that a condition that there is no such file does not hold.
    private const string EvaluatedProject = "SvaEvaluatedProject";
    private const string EvaluatedCustomBeforeMicrosoftCommonTargets = "SvaEvaluatedCustomBeforeMicrosoftCommonTargets";
    private const string EvaluatedCustomBeforeLanguageTargets = "SvaEvaluatedCustomBeforeLanguageTargets";
    private const string CSharp = "C#";
    private const string TargetFrameworkProperty = "TargetFramework";
    private const string ProjectDirectoryProperty = "MSBuildProjectDirectory";
    private const string ArgumentsItem = "CscCommandLineArgs";
    private const string ProjectReferenceItem = "ProjectReference";
    private const string PackageReferenceItem = "PackageReference";
    private const string PackageVersionItem = "PackageVersion";
    private const string VersionMetadata = "Version";
    private const string VersionOverrideMetadata = "VersionOverride";
    private const string MarkupWarnings = "SvaMarkupWarnings";

    // The properties that tell which compiler a build runs: a folder that the project chooses, or the one next to the task and the targets, of the SDK or of a package with a compiler.
    private const string CompilerToolPath = "CscToolPath";
    private const string CompilerTasksAssembly = "RoslynTasksAssembly";
    private const string CompilerTargets = "CSharpCoreTargetsPath";
    private const string CompilerAssembly = "Microsoft.CodeAnalysis.dll";
    private static readonly string[] CompileTargets = ["Compile"];

    // The codes of the markup compiler of WPF, which has at most 200 from each thousand, except from 4000. MSBuild knows no pattern for them.
    private static readonly string MarkupWarningCodes = string.Join(';', Enumerable.Range(1, 8).SelectMany(x => Enumerable.Range(x * 1000, x == 4 ? 1000 : 200)).Select(x => $"MC{x}"));

    private readonly ProjectCollection collection;
    private readonly EvaluationContext evaluationContext;
    private readonly BuildManager buildManager;
    private readonly CollectingLogger logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DesignTimeBuilds"/> class.
    /// </summary>
    /// <param name="collection">The project collection of the session.</param>
    /// <param name="evaluationContext">The evaluation context that the evaluations share.</param>
    /// <param name="buildManager">The build manager, whose build has begun.</param>
    /// <param name="logger">The logger of the build.</param>
    public DesignTimeBuilds(ProjectCollection collection, EvaluationContext evaluationContext, BuildManager buildManager, CollectingLogger logger)
    {
        this.collection = collection;
        this.evaluationContext = evaluationContext;
        this.buildManager = buildManager;
        this.logger = logger;
    }

    /// <summary>
    /// Runs the design-time build of a project for each of its target frameworks, when the project is restored.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The result.</returns>
    public Protocol.DesignTimeBuildResponse Run(Protocol.DesignTimeBuildRequest request)
    {
        // The project as a whole, with what a restore wrote, and without the file of sva, so that the file that the project imports itself is seen.
        var outerProperties = new Dictionary<string, string>(request.GlobalProperties, StringComparer.OrdinalIgnoreCase);
        outerProperties.Remove(CustomBeforeMicrosoftCommonProps);
        outerProperties.Remove(ChainedCustomBeforeMicrosoftCommonProps);
        ProjectInstance outer;
        try
        {
            outer = ProjectInstance.FromFile(request.ProjectFilePath, new ProjectOptions { GlobalProperties = outerProperties, ProjectCollection = this.collection, EvaluationContext = this.evaluationContext });
        }
        catch (InvalidProjectFileException exception)
        {
            return new Protocol.DesignTimeBuildResponse(null, false, [], [exception.Message], null);
        }

        var assetsFile = GetValue(outer, "ProjectAssetsFile");
        var language = GetLanguage(outer, request.ProjectFilePath);
        var isRestored = assetsFile != null && File.Exists(Path.GetFullPath(assetsFile, outer.Directory));
        if (!isRestored)
        {
            return new Protocol.DesignTimeBuildResponse(assetsFile, false, [], [], language);
        }

        var hostProperties = new Dictionary<string, string>
        {
            [ChainedCustomBeforeMicrosoftCommonProps] = GetValue(outer, CustomBeforeMicrosoftCommonProps) ?? string.Empty,
            [MarkupWarnings] = MarkupWarningCodes,
            [EvaluatedProject] = outer.FullPath,
            [EvaluatedCustomBeforeMicrosoftCommonTargets] = GetValue(outer, "CustomBeforeMicrosoftCommonTargets") ?? string.Empty,
            [EvaluatedCustomBeforeLanguageTargets] = GetValue(outer, language == CSharp ? "CustomBeforeMicrosoftCSharpTargets" : "CustomBeforeMicrosoftVisualBasicTargets") ?? string.Empty,
        };
        var targetFrameworks = (GetValue(outer, "TargetFrameworks") ?? GetValue(outer, TargetFrameworkProperty) ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!string.Equals(language, CSharp, StringComparison.OrdinalIgnoreCase))
        {
            // Only C# is compiled. A project of another language, such as VB or F#, gives no arguments of the C# compiler: it is evaluated for the assembly that a build writes,
            // which tells a project that references it, and that is not compiled either.
            var evaluated = targetFrameworks.Select(x => this.Evaluate(request, x, hostProperties, outer.Directory)).ToArray();
            return new Protocol.DesignTimeBuildResponse(assetsFile, true, evaluated, [], language);
        }

        var requestedState = new RequestedProjectState
        {
            PropertyFilters = ["TargetPath", "TargetRefPath", "AssemblyName", ProjectDirectoryProperty, TargetFrameworkProperty, CompilerToolPath, CompilerTasksAssembly, CompilerTargets],
            ItemFilters = new Dictionary<string, List<string>>
            {
                [ArgumentsItem] = [],
                [ProjectReferenceItem] = [],
                [PackageReferenceItem] = [VersionMetadata, VersionOverrideMetadata],
                [PackageVersionItem] = [VersionMetadata],
            },
        };

        var builds = new List<Task<Protocol.DesignTimeTargetResult>>();
        foreach (var targetFramework in targetFrameworks)
        {
            var properties = new Dictionary<string, string?>(request.GlobalProperties!, StringComparer.OrdinalIgnoreCase)
            {
                [TargetFrameworkProperty] = targetFramework,
            };
            foreach (var (name, value) in hostProperties)
            {
                properties[name] = value;
            }

            var data = new BuildRequestData(request.ProjectFilePath, properties, null, CompileTargets, null, BuildRequestDataFlags.ProvideSubsetOfStateAfterBuild, requestedState);
            builds.Add(this.BuildAsync(data, targetFramework, outer.Directory));
        }

        var results = Task.WhenAll(builds).GetAwaiter().GetResult();
        return new Protocol.DesignTimeBuildResponse(assetsFile, true, results, [], language);
    }

    private static string GetLanguage(ProjectInstance outer, string projectFilePath)
    {
        // A project with more than one target framework sets no language as a whole, so its file tells it, as it tells MSBuild which targets to import.
        var extension = Path.GetExtension(projectFilePath);
        return GetValue(outer, "Language") ?? extension.ToLowerInvariant() switch
        {
            ".csproj" => CSharp,
            ".vbproj" => "VB",
            ".fsproj" => "F#",
            _ => extension,
        };
    }

    private static string? GetValue(ProjectInstance instance, string name)
    {
        var value = instance.GetPropertyValue(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static Protocol.DesignTimeTargetResult Read(ProjectInstance? state, string targetFramework, string projectDirectory, bool succeeded, string[] errors, string[] markupErrors)
    {
        if (state == null)
        {
            return new Protocol.DesignTimeTargetResult(targetFramework, false, errors, projectDirectory, string.Empty, string.Empty, null, [], [], [], markupErrors, null);
        }

        // The state of a build on another node knows no directory of the project, so paths are made full from the one the project evaluates.
        var directory = GetValue(state, ProjectDirectoryProperty) ?? projectDirectory;
        string? GetPath(string name) => GetValue(state, name) is { } value ? Path.GetFullPath(value, directory) : null;
        var centralVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in state.GetItems(PackageVersionItem))
        {
            centralVersions[item.EvaluatedInclude] = item.GetMetadataValue(VersionMetadata);
        }

        var packageReferences = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in state.GetItems(PackageReferenceItem))
        {
            var version = new[] { item.GetMetadataValue(VersionOverrideMetadata), item.GetMetadataValue(VersionMetadata), centralVersions.GetValueOrDefault(item.EvaluatedInclude) }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            if (version != null)
            {
                packageReferences[item.EvaluatedInclude] = version.Trim();
            }
        }

        return new Protocol.DesignTimeTargetResult(
            targetFramework,
            succeeded,
            errors,
            directory,
            GetValue(state, "AssemblyName") ?? string.Empty,
            GetPath("TargetPath") ?? string.Empty,
            GetPath("TargetRefPath"),
            state.GetItems(ArgumentsItem).Select(x => x.EvaluatedInclude).ToArray(),
            state.GetItems(ProjectReferenceItem).Select(x => Path.GetFullPath(x.EvaluatedInclude, directory)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            packageReferences,
            markupErrors,
            GetCompilerVersion(GetPath(CompilerToolPath) ?? Path.GetDirectoryName(GetPath(CompilerTasksAssembly) ?? GetPath(CompilerTargets))));
    }

    private static string? GetCompilerVersion(string? directory)
    {
        if (directory == null)
        {
            return null;
        }

        // The compiler for .NET is in a folder of its own next to the task, and a folder that a project chooses has it directly.
        var path = new[] { Path.Combine(directory, "bincore", CompilerAssembly), Path.Combine(directory, CompilerAssembly) }.FirstOrDefault(File.Exists);
        try
        {
            return path == null ? null : AssemblyName.GetAssemblyName(path).Version?.ToString();
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private Protocol.DesignTimeTargetResult Evaluate(Protocol.DesignTimeBuildRequest request, string targetFramework, IReadOnlyDictionary<string, string> hostProperties, string projectDirectory)
    {
        var properties = new Dictionary<string, string>(request.GlobalProperties, StringComparer.OrdinalIgnoreCase)
        {
            [TargetFrameworkProperty] = targetFramework,
        };
        foreach (var (name, value) in hostProperties)
        {
            properties[name] = value;
        }

        try
        {
            var instance = ProjectInstance.FromFile(request.ProjectFilePath, new ProjectOptions { GlobalProperties = properties, ProjectCollection = this.collection, EvaluationContext = this.evaluationContext });
            return Read(instance, targetFramework, projectDirectory, true, [], []) with { ProjectReferences = [] };
        }
        catch (InvalidProjectFileException exception)
        {
            return Read(null, targetFramework, projectDirectory, false, [exception.Message], []);
        }
    }

    private Task<Protocol.DesignTimeTargetResult> BuildAsync(BuildRequestData data, string targetFramework, string projectDirectory)
    {
        var completion = new TaskCompletionSource<Protocol.DesignTimeTargetResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var submission = this.buildManager.PendBuildRequest(data);
        submission.ExecuteAsync(
            done =>
            {
                try
                {
                    var result = done.BuildResult;
                    var succeeded = result?.OverallResult == BuildResultCode.Success;
                    var errors = this.logger.TakeErrors(done.SubmissionId);
                    var markupErrors = this.logger.TakeMarkupErrors(done.SubmissionId);
                    if (!succeeded && errors.Length == 0)
                    {
                        errors = [result?.Exception?.Message ?? $"The design-time build of {targetFramework} failed without an error."];
                    }

                    completion.SetResult(Read(result?.ProjectStateAfterBuild, targetFramework, projectDirectory, succeeded, errors, markupErrors));
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            },
            null);
        return completion.Task;
    }
}
