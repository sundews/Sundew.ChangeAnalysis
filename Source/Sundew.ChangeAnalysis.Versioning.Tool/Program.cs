// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.ToolHost;
using Sundew.ChangeAnalysis.Versioning.DesignTime;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Projects;
using Sundew.ChangeAnalysis.Versioning.Sources;
using Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

/// <summary>
/// Tells whether the changes since the last release are major, minor or patch changes, and checks the versions of the packages against them:
/// the packages of the build are compared with those of the release, and the changes of the sources since the release tell what changed without changing the API.
/// The bump that the version needs goes to the standard output on its own, and everything else to the standard error, so that the output can be used as it is, such as by a tool that computes the version.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Failed = 1;
    private const int AboveMaxBump = 2;
    private const string ErrorCode = "SVA1001";
    private const string MaxBumpErrorCode = "SVA1002";
    private const string WarningCode = "SVA1003";
    private const string SymbolsPackageExtension = ".snupkg";
    private const int MaximumFilesInMessage = 5;
    private const int ShortCommitLength = 7;
    private static readonly char[] RevisionCharacters = ['~', '^', ':'];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly ToolDiagnostics Diagnostics = new("Sundew.ChangeAnalysis.Versioning", Console.Error);
    private static TextWriter bumpOutput = Console.Out;

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments, see <see cref="ToolArguments.Usage"/>.</param>
    /// <returns>Zero when the comparison ran, one when it could not run, and two when the changes need a bump above <c>--max-bump</c>.</returns>
    public static async Task<int> Main(string[] args)
    {
        // The standard output has the bump alone. Whatever else writes to the console, such as a source generator that the prediction runs in this process, writes to the standard error,
        // as a build does not show it to its caller either.
        bumpOutput = Console.Out;
        Console.SetOut(Console.Error);
        using var cancellationTokenSource = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationTokenSource.Cancel();
        };

        if (!ToolArguments.Parse(args).TryGet(out var arguments, out var argumentsError))
        {
            return Fail(argumentsError + Environment.NewLine + ToolArguments.Usage);
        }

        try
        {
            return await RunAsync(arguments, cancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Fail("The comparison was canceled.");
        }
    }

    private static async Task<int> RunAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        if (arguments.IsPrediction)
        {
            return await PredictAsync(arguments, cancellationToken).ConfigureAwait(false);
        }

        if (!PackageReader.Read(arguments.PackagesPath!).TryGet(out var packages, out var packagesError))
        {
            return Fail(packagesError.Message);
        }

        var globalPackages = new GlobalPackagesFolder(GlobalPackagesFolder.GetDefaultPath());
        if (!arguments.ComparesSources)
        {
            if (!PackageReader.Read(arguments.BaselinePath!).TryGet(out var packageBaseline, out var packageBaselineError))
            {
                return Fail(packageBaselineError.Message);
            }

            // Without the changes of the sources there is no base to evaluate the projects at, so a package of the baseline that no project packs anymore is the one that was removed.
            ProjectContext? baselineProjectContext = null;
            if (arguments.ProjectsPath != null)
            {
                var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath, null, null, null, null, false, cancellationToken).ConfigureAwait(false);
                if (!sidesResult.TryGet(out var sides, out var sidesError))
                {
                    return Fail(sidesError);
                }

                WriteProjectNotes(sides, packages);
                var removed = packageBaseline
                    .Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase)) && !sides.HeadPackages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase)))
                    .Select(x => new RemovedPackage(x.Id, x.Version, $"it is in the baseline, and no project of {arguments.ProjectsPath} packs it"))
                    .ToList();
                baselineProjectContext = new ProjectContext(false, null, removed, []);
            }

            // The packages that a repository builds depend on each other, and the ones on each side are the versions that go together.
            // Without the changes of the sources, a package without a package in the baseline may be one that was not given, so it is not known to be added.
            return Finish(arguments, packages, packageBaseline, [globalPackages], null, _ => false, baselineProjectContext, cancellationToken);
        }

        if (!CreateChangeSource(arguments).TryGet(out var createdChangeSource, out var changeSourceError))
        {
            return Fail(changeSourceError);
        }

        var (changeSource, rootDirectory, scheme) = createdChangeSource;

        IReadOnlyList<Package>? givenBaseline = null;
        if (arguments.BaselinePath != null)
        {
            if (!PackageReader.Read(arguments.BaselinePath).TryGet(out var readBaseline, out var givenBaselineError))
            {
                return Fail(givenBaselineError.Message);
            }

            givenBaseline = readBaseline;
        }

        // The packages and the result of an earlier run are not changes of the code, wherever they were written.
        var (excludedFiles, excludedDirectories) = GetExcludedPaths(arguments, packages.Concat(givenBaseline ?? []));
        var changesResult = await new ExcludingChangeSource(changeSource, excludedFiles, excludedDirectories).GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!changesResult.TryGet(out var changeSet, out var changesError))
        {
            return Fail(changesError.Message);
        }

        var changeBase = changeSet.Bases.FirstOrDefault();

        // Without packages of a release, the packages are compared with their sources as they were at the base. The version that the base was released as, when it is given, is that of the release.
        var foundVersion = arguments.BaseVersion ?? GetVersion(changeSet.Bases);

        // The projects at the base tell which of its packages are not packed anymore, unless a package of the build has the id.
        ProjectContext? projectContext = null;
        if (arguments.ProjectsPath != null)
        {
            if (changeSource is not ITreeSource treeSource)
            {
                return Fail($"The change source '{scheme}' cannot give the files of the base of its changes, so the projects at the base cannot be evaluated for --projects.");
            }

            var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath, rootDirectory, treeSource, changeBase, foundVersion, false, cancellationToken).ConfigureAwait(false);
            if (!sidesResult.TryGet(out var sides, out var sidesError))
            {
                return Fail(sidesError);
            }

            WriteProjectNotes(sides, packages);
            projectContext = new ProjectContext(false, foundVersion, GetRemoved(sides, rootDirectory, arguments.ProjectsPath, packages.Select(x => x.Id)), []);
        }

        var isSourceBase = givenBaseline == null && (arguments.Base ?? (foundVersion == null ? BaseKind.Sources : BaseKind.Release)) == BaseKind.Sources;
        var sourceComparison = SourceComparer.Compare(changeSet, packages, new SourceComparisonOptions(rootDirectory) { ComparesPackages = !isSourceBase }, cancellationToken);

        // A package is looked for in the NuGet sources that a restore of its project uses.
        var settingsDirectories = packages.ToDictionary(x => x.Id, x => GetSettingsDirectories(sourceComparison.GetPackage(x.Id), Path.GetFullPath(arguments.RepositoryPath)), StringComparer.OrdinalIgnoreCase);
        if (!ReleaseBaseline.Create(settingsDirectories.Values.SelectMany(x => x), cancellationToken).TryGet(out var releaseBaseline, out var feedsError))
        {
            return Fail(feedsError);
        }

        using (releaseBaseline)
        {
            var feeds = releaseBaseline.Feeds;
            var sourceContext = new SourceContext(changeBase, changeSet.FileChanges.Count, sourceComparison, feeds);
            if (givenBaseline != null)
            {
                // A package that is not in the given baseline is added when the changes of the sources tell that it is new, and may otherwise be one that was not given.
                return Finish(arguments, packages, givenBaseline, [globalPackages, .. feeds], sourceContext, package => IsNew(package, sourceComparison.GetPackage(package.Id), rootDirectory, changeSet), projectContext, cancellationToken);
            }

            if (isSourceBase)
            {
                // A package whose projects were added since is a first release, and so is one with nothing to compile whose project was not there at the base, such as a tool.
                var sourceBaseOptions = new SourceBaseOptions(rootDirectory) { BaseVersion = foundVersion, BaseCommit = changeBase?.Id };
                return Finish(
                    arguments,
                    packages,
                    package => sourceComparison.GetPackage(package.Id) is var sourceChanges && IsNew(package, sourceChanges, rootDirectory, changeSet)
                        ? null
                        : SourceBaseComparer.Compare(package, changeSet, sourceBaseOptions, sourceChanges, cancellationToken),
                    [],
                    sourceContext,
                    _ => true,
                    projectContext);
            }

            if (foundVersion is not { } baseVersion)
            {
                return Fail($"The base {Describe(changeBase)} of the changes has no version in its name, so which packages consumers have is not known: give them with --baseline, name the tag of a release with --since tag:<pattern>, give the version that the base was released as with --base-version, or compare with the sources with --base sources.");
            }

            // The packages of a release are those of its version. A package whose projects were all added since is new, and the release did not have it,
            // and so is one that no source has any version of, unless a project of it was there at the base.
            var findResult = releaseBaseline.Find(
                packages,
                baseVersion,
                x => settingsDirectories[x.Id],
                x => sourceComparison.GetPackage(x.Id) is { IsAddedSinceBase: true, HasProjectFromBase: false },
                x => sourceComparison.GetPackage(x.Id)?.HasProjectFromBase == true,
                globalPackages,
                Describe(changeBase),
                x => Diagnostics.WriteWarning(WarningCode, x));
            if (!findResult.TryGet(out var foundBaseline, out var missing))
            {
                WriteProblems(feeds);
                return Fail($"The packages of {Describe(changeBase)} are not found: {string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} in neither the global packages folder nor the NuGet sources of the repository ({ReleaseBaseline.DescribeSources(feeds)}). Give them with --baseline, or compare with the sources with --base sources.");
            }

            // A package of the release that was not found was taken to be new above.
            return Finish(arguments, packages, foundBaseline, [globalPackages, .. feeds], sourceContext, _ => true, projectContext, cancellationToken);
        }
    }

    private static async Task<int> PredictAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        var globalPackages = new GlobalPackagesFolder(GlobalPackagesFolder.GetDefaultPath());
        if (!CreateChangeSource(arguments).TryGet(out var createdChangeSource, out var changeSourceError))
        {
            return Fail(changeSourceError);
        }

        var (changeSource, rootDirectory, scheme) = createdChangeSource;
        if (changeSource is not ITreeSource treeSource)
        {
            return Fail($"The change source '{scheme}' cannot give the files of the base of its changes, so the projects at the base cannot be evaluated for --projects.");
        }

        // The result of an earlier run is not a change of the code. Without a release to compare with, every project that is packed is a first release.
        var (excludedFiles, _) = GetExcludedPaths(arguments, []);
        var changesResult = await new ExcludingChangeSource(changeSource, excludedFiles).GetChangesAsync(cancellationToken).ConfigureAwait(false);
        ChangeSet? changeSet = null;
        if (!changesResult.TryGet(out var changes, out var changesError))
        {
            if (changesError is not (GitError.NoMatchingTag or GitError.OnlyPrereleaseTags))
            {
                return Fail(changesError.Message);
            }

            Diagnostics.WriteWarning(WarningCode, $"{changesError.Message} So there is no release to compare with, and every project that is packed is a first release.");
        }
        else
        {
            changeSet = changes;
        }

        var changeBase = changeSet?.Bases.FirstOrDefault();
        var baseVersion = changeSet == null ? null : arguments.BaseVersion ?? GetVersion(changeSet.Bases);

        // With --base sources, the public API is compared with the projects at the base, compiled from the copy of the base that they are evaluated in, which is kept until then.
        var comparesApiWithSources = arguments.Base == BaseKind.Sources;
        var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath!, rootDirectory, treeSource, changeBase, baseVersion, comparesApiWithSources, cancellationToken).ConfigureAwait(false);
        if (!sidesResult.TryGet(out var sides, out var sidesError))
        {
            return Fail(sidesError);
        }

        using var baseTree = sides.Tree;
        WriteProjectNotes(sides, null);
        var packages = sides.HeadPackages;
        var baseline = sides.BasePackages ?? ValueArray<Package>.Empty;

        // What only the package of one of the projects that pack an id tells is not told of the others. A .NET tool has neither an API nor dependencies to compare.
        foreach (var package in sides.Pairs == null ? [] : packages.Where(x => x.Frameworks.Count > 0))
        {
            if (sides.Head.Count(x => x.IsGiven && x.IsPackable && string.Equals(x.PackageId, package.Id, StringComparison.OrdinalIgnoreCase)) is var projectCount && projectCount > 1)
            {
                Diagnostics.WriteWarning(WarningCode, $"{projectCount} projects pack {package.Id}, and the API, the dependencies and the files are only compared for {Path.GetRelativePath(rootDirectory, package.Source).Replace(Path.DirectorySeparatorChar, '/')}. A change of the sources of the others is taken to leave their API as it is.");
            }
        }

        // A version that a project declares is the floor of the bump, against the version of the release, or against the version that the project declared at the base when the base has none.
        // Only a version that was changed since the base counts: a project that declares none evaluates to the default of the SDK, 1.0.0, on both sides, and so does one whose version
        // is set by the build, such as from a tag, which cannot be told apart from a version that the project declares. A project that was added since has no version to compare with.
        // The declared level is a level of the version itself, which a version below 1.0 does not shift: 1.0.0 after 0.3.0 is a major version, as it says.
        // Projects that pack the same id have versions of their own, such as those of a .NET tool for each version of .NET, so each is compared with its own version at the base instead of that of the release.
        var declared = new List<(string Id, NuGetVersion BaseVersion, NuGetVersion Version, ChangeLevel Level)>();
        if (sides.Pairs is { } pairs)
        {
            foreach (var project in sides.Head.Where(x => x.IsGiven && x.IsPackable))
            {
                if (project.Version is not { } version || pairs.GetBase(project)?.Version is not { } baseDeclaredVersion || VersionComparer.VersionRelease.Equals(version, baseDeclaredVersion))
                {
                    continue;
                }

                var declaredBaseVersion = pairs.IsShared(project.PackageId) ? baseDeclaredVersion : baseVersion ?? baseDeclaredVersion;
                if (VersionLevels.GetDeclaredLevel(declaredBaseVersion, version) is var level && level > ChangeLevel.None)
                {
                    declared.Add((project.PackageId, declaredBaseVersion, version, level));
                }
            }
        }

        var projectContext = new ProjectContext(true, baseVersion, sides.Base == null ? [] : GetRemoved(sides, rootDirectory, arguments.ProjectsPath!, []), declared);
        if (changeSet == null)
        {
            return Finish(arguments, packages, _ => null, [], null, _ => false, projectContext);
        }

        // The public API of a package is compared with the package of the release, which only a base with a version has. The packages that the base did not pack are first releases.
        var baseIds = baseline.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<Package> apiBaseline = [];
        IReadOnlyList<NuGetFeeds> feeds = [];
        ReleaseBaseline? releaseBaseline = null;
        try
        {
            if (baseVersion == null && !comparesApiWithSources)
            {
                Diagnostics.WriteWarning(WarningCode, $"The base {Describe(changeBase)} has no version, so there is no release to compare the public API with: a changed declaration is taken to leave the API as it is. The version that a base was released as is given with --base-version, and --base sources compares with the projects at the base instead.");
            }
            else if (comparesApiWithSources && baseTree != null && packages.Where(x => baseIds.Contains(x.Id) && x.Frameworks.Count > 0).ToList() is { Count: > 0 } sourceComparedPackages)
            {
                // The projects at the base are restored in their copy and compiled in the same way as the projects, and no package of the release is read, so what only the packages of a build have is not compared.
                Console.Error.WriteLine($"The public API is compared with that of the projects at {Describe(changeBase)}, which are restored in a temporary copy and compiled as the projects are (--base sources), so no package of the release is read: what only the packages of a build have, such as assemblies and files that targets add when packing, is not compared.");
                var comparedIds = sourceComparedPackages.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var baseSources = new BaseSources(baseTree, Describe(changeBase), GetRelativeDirectory(rootDirectory, arguments.ProjectsPath!), baseline, baseline.Where(x => comparedIds.Contains(x.Id) && x.Frameworks.Count > 0).ToList());

                // Whether a build has the type helper of WPF only a build tells, so neither side has it.
                var predictionResult = await PredictApiAsync(arguments.ProjectsPath!, packages, sourceComparedPackages, sides.Head, _ => false, baseSources, cancellationToken).ConfigureAwait(false);
                if (!predictionResult.TryGet(out var prediction, out var predictionError))
                {
                    return Fail(predictionError);
                }

                packages = prediction.Packages;
                baseline = prediction.BasePackages ?? baseline;
                projectContext = projectContext with { Sdk = prediction.Sdk, ComparesApiWithSources = true };
            }
            else if (!comparesApiWithSources && baseVersion != null && packages.Where(x => baseIds.Contains(x.Id) && x.Frameworks.Count > 0).ToList() is { Count: > 0 } comparedPackages)
            {
                // The packages of the release are looked for first, since without them the API cannot be compared, which is what the projects are compiled for.
                var settingsDirectories = comparedPackages.ToDictionary(x => x.Id, x => (IReadOnlyList<string>)[ReleaseBaseline.GetSettingsDirectory(x.Source)], StringComparer.OrdinalIgnoreCase);
                if (!ReleaseBaseline.Create(settingsDirectories.Values.SelectMany(x => x), cancellationToken).TryGet(out releaseBaseline, out var feedsError))
                {
                    return Fail(feedsError);
                }

                feeds = releaseBaseline.Feeds;
                var findResult = releaseBaseline.Find(comparedPackages, baseVersion, x => settingsDirectories[x.Id], _ => false, _ => true, globalPackages, Describe(changeBase), x => Diagnostics.WriteWarning(WarningCode, x));
                if (!findResult.TryGet(out var foundBaseline, out var missing))
                {
                    WriteProblems(feeds);
                    return Fail($"The packages of {Describe(changeBase)} are not found: {string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} in neither the global packages folder nor the NuGet sources of the repository ({ReleaseBaseline.DescribeSources(feeds)}), so the public API cannot be compared with them.");
                }

                // What the XAML compiler of the Windows App SDK adds to the assemblies of the release would be told as removed, since the projects are not compiled with it.
                // Neither is a release compared that another project packed than the one that is compared, when several projects pack its id.
                apiBaseline = foundBaseline.Select(x => x switch
                {
                    _ when x.Frameworks.Any(framework => framework.Assemblies.Any(assembly => WindowsAppSdkXaml.IsIn(assembly.Image))) =>
                        x with { Api = new PackageApi.NotPredicted($"the XAML compiler of the Windows App SDK added public types and members to the assemblies of {x.Id} {x.Version}, which only a build does; --base sources compares its API with the projects at the base, which have none of them either") },
                    _ when sides.Pairs?.IsReleaseProjectKnown(x.Id) == false && baseline.First(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase)) is var basePackage && !HasSameFrameworks(basePackage, x) =>
                        x with { Api = new PackageApi.NotPredicted($"several projects pack {x.Id}, and the one that packed {x.Version} is not known; --base sources compares its API with the projects at the base") },
                    _ => x,
                }).ToList();
                var predictionResult = await PredictApiAsync(arguments.ProjectsPath!, packages, comparedPackages, sides.Head, GetKeepsXamlTypeHelper(comparedPackages, foundBaseline), null, cancellationToken).ConfigureAwait(false);
                if (!predictionResult.TryGet(out var prediction, out var predictionError))
                {
                    return Fail(predictionError);
                }

                packages = prediction.Packages;
                projectContext = projectContext with { Sdk = prediction.Sdk };
            }

            // The packages of the projects map the changed files to the packages as the debug information of a build does. The API of a package that was not compiled is not compared,
            // and the documentation file that a build writes is not there to compare.
            var packagesWithoutApi = packages.Where(x => x.Api is not PackageApi.Predicted).Concat(apiBaseline.Where(x => x.Api is PackageApi.NotPredicted)).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var sourceComparison = SourceComparer.Compare(changeSet, packages, new SourceComparisonOptions(rootDirectory) { ComparesPackages = true, PackagesWithoutApi = packagesWithoutApi, ComparesDocumentationFiles = false }, cancellationToken);
            var sourceContext = new SourceContext(changeBase, changeSet.FileChanges.Count, sourceComparison, feeds);
            return Finish(arguments, packages, baseline, [globalPackages, .. feeds], sourceContext, package => !baseIds.Contains(package.Id), projectContext, apiBaseline, cancellationToken);
        }
        finally
        {
            releaseBaseline?.Dispose();
        }
    }

    private static async Task<R<(ValueArray<Package> Packages, ValueArray<Package>? BasePackages, PredictionSdk Sdk), string>> PredictApiAsync(
        string projectsPath,
        ValueArray<Package> packages,
        IReadOnlyList<Package> comparedPackages,
        IReadOnlyList<EvaluatedProject> projects,
        Func<DesignTimeUnit, bool> keepsXamlTypeHelper,
        BaseSources? baseSources,
        CancellationToken cancellationToken)
    {
        // MSBuild of the SDK that the projects choose runs in a process of its own, on the runtime of that SDK.
        var fullPath = Path.GetFullPath(projectsPath);
        var projectsDirectory = Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath)!;
        if (!(await SdkLocator.ResolveAsync(projectsDirectory, cancellationToken).ConfigureAwait(false)).TryGet(out var sdk, out var sdkError))
        {
            return R.Error(sdkError.Message);
        }

        WriteGlobalJsonWarnings(projectsDirectory, projects.Select(x => x.ProjectFilePath));
        var compilerVersion = typeof(Microsoft.CodeAnalysis.Compilation).Assembly.GetName().Version;
        if (sdk.CompilerVersion != null && compilerVersion != null && sdk.CompilerVersion > compilerVersion)
        {
            Diagnostics.WriteWarning(WarningCode, $"The compiler {sdk.CompilerProductVersion ?? sdk.CompilerVersion.ToString()} of the SDK {sdk.Version} is newer than the one of sva, {compilerVersion}: source generators that were built for it are not run, and newer language features are not known, so the API of a package that needs them is not compared. Update sva.");
        }

        // The projects at the base are restored in their copy as the projects were restored before the prediction, with the same SDK, since the copy has the global.json files of now.
        if (baseSources != null)
        {
            var restoreDirectory = baseSources.Tree.GetNearestDirectory(baseSources.RelativeDirectory);
            var restoreResult = await BaseRestore.RestoreAsync(sdk, restoreDirectory, baseSources.ComparedPackages.Select(x => x.Source).ToList(), baseSources.Description, cancellationToken).ConfigureAwait(false);
            if (!restoreResult.TryGet(out _, out var restoreError))
            {
                return R.Error(restoreError);
            }
        }

        var intermediateRoot = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N"));
        if (!(await BuildHostProcess.StartAsync(sdk, projectsDirectory, cancellationToken).ConfigureAwait(false)).TryGet(out var host, out var hostError))
        {
            return R.Error(hostError.Message);
        }

        try
        {
            await using (host.ConfigureAwait(false))
            {
                var globalProperties = new Dictionary<string, string>
                {
                    // The compiler arguments of a Release build, without compiling, building the referenced projects or writing to the repository, also after a build, after which the compile is up to date.
                    ["Configuration"] = "Release",
                    ["DesignTimeBuild"] = "true",
                    ["SkipCompilerExecution"] = "true",
                    ["ProvideCommandLineArgs"] = "true",
                    ["BuildProjectReferences"] = "false",
                    ["NonExistentFile"] = @"__NonExistentSubDir__\__NonExistentFile__",
                    ["CustomBeforeMicrosoftCommonProps"] = Path.Combine(BuildHostProcess.HostDirectory, "Sva.DesignTime.props"),
                    ["SvaIntermediateRoot"] = intermediateRoot,
                }.ToImmutableSortedDictionary(StringComparer.Ordinal);
                var runner = new BuildHostDesignTimeBuildRunner(host);
                if (!(await CompileAsync(runner, globalProperties, comparedPackages, keepsXamlTypeHelper, $"Restore the projects before the prediction, such as with 'dotnet restore {projectsPath}'.", cancellationToken).ConfigureAwait(false)).TryGet(out var unitApis, out var compileError))
                {
                    return R.Error(compileError);
                }

                var skippedGenerators = unitApis.SelectMany(x => x.SkippedGenerators).Distinct(StringComparer.Ordinal).ToList();
                foreach (var skippedGenerator in skippedGenerators)
                {
                    Diagnostics.WriteWarning(WarningCode, skippedGenerator);
                }

                // The projects at the base are compiled in the same way, from their copy, which has what their restore wrote.
                ValueArray<Package>? basePackages = null;
                if (baseSources != null)
                {
                    if (!(await CompileAsync(runner, globalProperties, baseSources.ComparedPackages, keepsXamlTypeHelper, $"The projects at {baseSources.Description} were restored in their copy for --base sources.", cancellationToken).ConfigureAwait(false)).TryGet(out var baseUnitApis, out var baseCompileError))
                    {
                        return R.Error(baseCompileError);
                    }

                    // The base is compiled with the SDK of now. One that is skipped on both sides makes no difference between them, and the release may have been built with a newer SDK that ran the others.
                    foreach (var skippedGenerator in baseUnitApis.SelectMany(x => x.SkippedGenerators).Distinct(StringComparer.Ordinal).Except(skippedGenerators, StringComparer.Ordinal))
                    {
                        Diagnostics.WriteWarning(WarningCode, $"At {baseSources.Description}: {skippedGenerator} When the release was built with a newer compiler, its API had what they add, and the comparison does not.");
                    }

                    basePackages = PredictedApi.Attach(baseSources.Packages, baseUnitApis);
                }

                var ready = host.Ready!;
                return R.Success((PredictedApi.Attach(packages, unitApis), basePackages, new PredictionSdk(ready.SdkVersion, ready.MSBuildVersion, sdk.CompilerProductVersion)));
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(intermediateRoot))
                {
                    Directory.Delete(intermediateRoot, true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // What the design-time builds wrote is in the temporary folder, which is cleaned up by the system as well.
            }
        }
    }

    private static async Task<R<ValueArray<UnitApi>, string>> CompileAsync(
        BuildHostDesignTimeBuildRunner runner,
        ImmutableSortedDictionary<string, string> globalProperties,
        IReadOnlyList<Package> comparedPackages,
        Func<DesignTimeUnit, bool> keepsXamlTypeHelper,
        string restoreAdvice,
        CancellationToken cancellationToken)
    {
        // The projects of the packages, and those that they reference, also as analyzers, which are compiled with them.
        var apiProjects = comparedPackages.Select(x => x.Source).Distinct(PathComparer).ToList();
        var built = new Dictionary<string, DesignTimeProject>(PathComparer);
        var next = apiProjects;
        while (next.Count > 0)
        {
            var results = await Task.WhenAll(next.Select(x => runner.RunAsync(new DesignTimeBuildRequest(x, globalProperties), cancellationToken))).ConfigureAwait(false);
            foreach (var result in results)
            {
                if (!result.TryGet(out var project, out var error))
                {
                    return R.Error(error is ProjectError.NotRestored ? $"{error.Message} {restoreAdvice}" : error.Message);
                }

                if (!RestoreCheck.Check(project).TryGet(out _, out var restoreError))
                {
                    return R.Error($"{restoreError.Message} {restoreAdvice}");
                }

                built[project.ProjectFilePath] = project;
            }

            next = built.Values.SelectMany(x => x.Units).SelectMany(x => x.ProjectReferences).Where(x => !built.ContainsKey(x) && File.Exists(x)).Distinct(PathComparer).ToList();
        }

        if (!(await XamlReferences.CompleteAsync(runner, globalProperties, built, keepsXamlTypeHelper, cancellationToken).ConfigureAwait(false)).TryGet(out var completed, out var xamlError))
        {
            return R.Error(xamlError.Message);
        }

        var units = completed.Values.SelectMany(x => x.Units).ToList();
        var apiUnits = apiProjects.SelectMany(x => completed[x].Units).ToList();
        return R.Success(await DesignTimeCompiler.CompileAsync(units, apiUnits, keepsXamlTypeHelper, cancellationToken).ConfigureAwait(false));
    }

    private static string GetRelativeDirectory(string rootDirectory, string projectsPath)
    {
        // The directory of the projects relative to the root of the repository: the folder itself, or the one that the solution or the project file is in.
        var fullPath = Path.GetFullPath(projectsPath);
        return Path.GetRelativePath(rootDirectory, Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath) ?? fullPath);
    }

    private static Func<DesignTimeUnit, bool> GetKeepsXamlTypeHelper(IReadOnlyList<Package> comparedPackages, IReadOnlyList<Package> releasePackages)
    {
        // Whether a build has the type helper of WPF only a build tells, so the assembly of a framework has it when the release has it, which a change of the XAML seldom changes.
        var releases = releasePackages.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        return unit =>
        {
            var framework = NuGetFramework.Parse(unit.TargetFramework);
            return comparedPackages.Where(x => PathComparer.Equals(x.Source, unit.ProjectFilePath)).Any(package =>
                releases.TryGetValue(package.Id, out var release)
                && release.Frameworks.FirstOrDefault(x => IsSameFramework(framework, x.Framework))?.Assemblies.FirstOrDefault(x => string.Equals(x.Name, unit.AssemblyName, StringComparison.OrdinalIgnoreCase)) is { } assembly
                && XamlTypeHelper.IsIn(assembly.Image));
        };
    }

    private static void WriteGlobalJsonWarnings(string projectsDirectory, IEnumerable<string> projectFilePaths)
    {
        // One SDK builds all projects, the one that the directory of the projects chooses. A global.json between it and a project that chooses another one is not followed.
        var sdkVersion = GetSdkVersion(projectsDirectory);
        var checkedDirectories = new HashSet<string>(PathComparer);
        foreach (var projectFilePath in projectFilePaths)
        {
            for (var directory = Path.GetDirectoryName(projectFilePath); directory != null && directory.Length > projectsDirectory.Length && checkedDirectories.Add(directory); directory = Path.GetDirectoryName(directory))
            {
                var globalJson = Path.Combine(directory, "global.json");
                if (File.Exists(globalJson) && GetSdkVersion(directory) is { } version && version != sdkVersion)
                {
                    Diagnostics.WriteWarning(WarningCode, $"{globalJson} chooses the SDK {version}, and the projects are built with the one that {projectsDirectory} chooses, {sdkVersion ?? "the newest"}.");
                }
            }
        }
    }

    private static string? GetSdkVersion(string directory)
    {
        for (var current = directory; current != null; current = Path.GetDirectoryName(current))
        {
            var path = Path.Combine(current, "global.json");
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path), new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true });
                return document.RootElement.TryGetProperty("sdk", out var sdk) && sdk.TryGetProperty("version", out var version) ? version.GetString() : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private static R<(IChangeSource ChangeSource, string RootDirectory, string Scheme), string> CreateChangeSource(ToolArguments arguments)
    {
        // The plugins are chosen before anything is read from the repository, so that a wrong option fails at once.
        if (!PluginCatalog.Create([typeof(GitChangeSourcePlugin).Assembly], [PluginKind.ChangeSource], arguments.PluginPaths).TryGet(out var catalog, out var catalogError))
        {
            return R.Error(catalogError);
        }

        var (scheme, value) = arguments.ChangeSource;
        if (!catalog.GetChangeSource(scheme).TryGet(out var changeSourcePlugin, out var changeSourcePluginError))
        {
            return R.Error(changeSourcePluginError);
        }

        if (!changeSourcePlugin.Create(value, arguments.RepositoryPath).TryGet(out var changeSource, out var changeSourceCreateError))
        {
            return R.Error(changeSourceCreateError);
        }

        if (changeSourcePlugin.GetRootDirectory(arguments.RepositoryPath) is not { } rootDirectory)
        {
            return R.Error($"The path '{Path.GetFullPath(arguments.RepositoryPath)}' is not inside a repository that the change source '{scheme}' knows, so the sources of the packages are not known.");
        }

        return R.Success((changeSource, rootDirectory, scheme));
    }

    private static async Task<R<ProjectSides, string>> EvaluateProjectsAsync(string projectsPath, string? rootDirectory, ITreeSource? treeSource, ChangeBase? changeBase, NuGetVersion? baseVersion, bool keepsBase, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(projectsPath);
        var relativePath = rootDirectory == null ? null : Path.GetRelativePath(rootDirectory, fullPath);
        if (relativePath != null && (Path.IsPathRooted(relativePath) || relativePath == ".." || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            return R.Error($"The projects '{fullPath}' are not inside the repository '{rootDirectory}', so they cannot be found at the base of the changes.");
        }

        if (!ProjectFiles.Find(fullPath).TryGet(out var headFiles, out var headFilesError))
        {
            return R.Error(headFilesError.Message);
        }

        var notes = new List<string>(headFiles.Notes);
        var evaluator = new ProjectEvaluator(new DotnetProjectEvaluationRunner());
        var headResult = await evaluator.EvaluateAsync(headFiles.ProjectFilePaths, cancellationToken).ConfigureAwait(false);
        if (!headResult.TryGet(out var head, out var headError))
        {
            return R.Error(headError.Message);
        }

        // A framework whose pruned packages the SDK could not tell, such as one whose packs are not installed, has them among its dependencies, which its package would not have.
        notes.AddRange(head.Where(x => x.IsGiven && x.IsPackable).SelectMany(x => x.Frameworks.Where(framework => !framework.IsPruningKnown).Select(framework => (Project: x, Framework: framework)))
            .Select(x => $"The SDK could not tell which packages {x.Framework.TargetFramework} of {x.Project.PackageId} prunes, so its dependencies are taken as they are referenced, and a package that NuGet prunes from them is a difference that its package does not have."));

        // The packages on both sides have the version of the release, so that the references between the packages of the repository, which share it, compare equal.
        // Without the version of a release, they have the version that the project declares now.
        var defaultVersion = new NuGetVersion(1, 0, 0);
        ValueArray<Package> CreateHeadPackages(Func<EvaluatedProject, bool> isPreferred) => ProjectPackages.Create(head, x => baseVersion ?? x.Version ?? defaultVersion, isPreferred);
        if (changeBase == null || treeSource == null || relativePath == null)
        {
            return R.Success(new ProjectSides(head, null, null, CreateHeadPackages(_ => false), null, notes));
        }

        var description = Describe(changeBase);
        var treeResult = await BaseTree.WriteAsync(treeSource, changeBase, description, rootDirectory!, cancellationToken).ConfigureAwait(false);
        if (!treeResult.TryGet(out var tree, out var treeError))
        {
            return R.Error(treeError);
        }

        // The copy is deleted once the projects at the base are evaluated, unless they are compiled as well, by the caller, which deletes it then.
        var isTreeKept = false;
        try
        {
            ValueArray<string> baseProjectFiles;
            if (tree.Map(relativePath, description) is not { } basePath)
            {
                // Without the solution, project or folder at the base, the projects at the base are those of it now that were there then. Taking every project of a folder instead
                // would count a project that the base did not pack, such as a sample outside of the solution, as removed.
                baseProjectFiles = headFiles.ProjectFilePaths.Select(x => Path.GetFullPath(Path.Combine(tree.Directory, Path.GetRelativePath(rootDirectory!, x)))).Where(File.Exists).ToValueArray();
            }
            else if (ProjectFiles.Find(basePath).TryGet(out var baseFiles, out var baseFilesError))
            {
                baseProjectFiles = baseFiles.ProjectFilePaths;
                notes.AddRange(baseFiles.Notes);
            }
            else
            {
                return R.Error($"The projects at {description} could not be found: {baseFilesError.Message}");
            }

            notes.AddRange(tree.Notes);
            var baseResult = await evaluator.EvaluateAsync(baseProjectFiles, cancellationToken).ConfigureAwait(false);
            if (!baseResult.TryGet(out var baseProjects, out var baseError))
            {
                return R.Error($"The projects at {description} could not be evaluated: {baseError.Message}");
            }

            // The files that the packages of the base pack are read before the copy is deleted.
            var pairs = ProjectPairs.Create(head, rootDirectory!, baseProjects, tree.Directory, baseVersion);
            var headPackages = CreateHeadPackages(pairs.IsCompared);
            var headVersions = headPackages.ToDictionary(x => x.Id, x => x.Version, StringComparer.OrdinalIgnoreCase);
            var basePackages = ProjectPackages.Create(baseProjects, x => baseVersion ?? (pairs.GetHead(x) is { } headProject ? headProject.Version ?? defaultVersion : headVersions.GetValueOrDefault(x.PackageId) ?? x.Version ?? defaultVersion), pairs.IsCompared);
            isTreeKept = keepsBase;
            return R.Success(new ProjectSides(head, baseProjects, tree.Directory, headPackages, basePackages, notes) { Pairs = pairs, Tree = keepsBase ? tree : null });
        }
        finally
        {
            if (!isTreeKept)
            {
                tree.Dispose();
            }
        }
    }

    private static List<RemovedPackage> GetRemoved(ProjectSides sides, string rootDirectory, string projectsPath, IEnumerable<string> packageIds)
    {
        // A package of the base that no project packs now was removed, unless a package of the build has its id.
        var kept = sides.HeadPackages.Select(x => x.Id).Concat(packageIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = new List<RemovedPackage>();
        foreach (var basePackage in sides.BasePackages ?? [])
        {
            if (kept.Contains(basePackage.Id))
            {
                continue;
            }

            var relativePath = Path.GetRelativePath(sides.BaseDirectory!, basePackage.Source);
            var projectFilePath = Path.GetFullPath(Path.Combine(rootDirectory, relativePath));
            var project = sides.Head.FirstOrDefault(x => PathComparer.Equals(x.ProjectFilePath, projectFilePath));
            var shownPath = relativePath.Replace(Path.DirectorySeparatorChar, '/');
            var reason = project switch
            {
                { IsGiven: true, IsPackable: false } => $"its project {shownPath} is not packable anymore",
                { IsGiven: true } => $"its project {shownPath} packs {project.PackageId} now",
                _ when File.Exists(projectFilePath) => $"its project {shownPath} is not among the projects of {projectsPath} anymore",
                _ => $"its project {shownPath} was deleted",
            };
            removed.Add(new RemovedPackage(basePackage.Id, basePackage.Version, reason));
        }

        return removed;
    }

    private static void WriteProjectNotes(ProjectSides sides, IReadOnlyList<Package>? packages)
    {
        foreach (var note in sides.Notes)
        {
            Diagnostics.WriteWarning(WarningCode, note);
        }

        // With the packages of the build, a project that is packed and has no package among them is one that was not given, and that is not compared.
        foreach (var package in packages == null ? [] : sides.HeadPackages.Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase))))
        {
            Diagnostics.WriteWarning(WarningCode, $"The project {package.Source} packs {package.Id}, which is not among the packages, so it is not compared.");
        }
    }

    private static bool HasSameFrameworks(Package projectPackage, Package release)
    {
        return projectPackage.Frameworks.Count == release.Frameworks.Count && projectPackage.Frameworks.All(x => release.Frameworks.Any(framework => IsSameFramework(x.Framework, framework.Framework)));
    }

    private static bool IsSameFramework(NuGetFramework projectFramework, NuGetFramework releaseFramework)
    {
        // The framework of the release has the version of its platform, such as net10.0-windows7.0, which the project need not name.
        return releaseFramework.Framework == projectFramework.Framework && releaseFramework.Version == projectFramework.Version && string.Equals(releaseFramework.Platform, projectFramework.Platform, StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> GetChangedDeclarations(PackageComparison comparison, PackageSourceChanges? sourceChanges)
    {
        // The declarations whose changes the sources tell, which the API of a package that was made from its project, and whose API was not compared, may have changed.
        return comparison.IsApiCompared || !comparison.Package.IsFromProject || sourceChanges == null
            ? []
            : sourceChanges.Changes.Where(x => x.DeclarationChange is { } change && change.Declaration.Kind != DeclarationKind.UsingDirectives).Select(x => x.Subject).Distinct(StringComparer.Ordinal).ToList();
    }

    private static bool IsNew(Package package, PackageSourceChanges? sourceChanges, string rootDirectory, ChangeSet changeSet)
    {
        // A package whose projects were added since the base is new, and so is one with nothing to compile whose project was not there at the base, such as a tool.
        return sourceChanges is { IsAddedSinceBase: true, HasProjectFromBase: false }
            || (sourceChanges?.HasProjectFromBase != true && !package.DebugInformation.Any(x => !x.IsTool && x.CompilationInputs.CanCompile) && IsProjectAddedSinceBase(package.Id, rootDirectory, changeSet));
    }

    private static int Finish(ToolArguments arguments, IReadOnlyList<Package> packages, IReadOnlyList<Package> baseline, IPackageSource[] sources, SourceContext? sourceContext, Func<Package, bool> isAdded, ProjectContext? projectContext, CancellationToken cancellationToken)
    {
        return Finish(arguments, packages, baseline, sources, sourceContext, isAdded, projectContext, [], cancellationToken);
    }

    private static int Finish(ToolArguments arguments, IReadOnlyList<Package> packages, IReadOnlyList<Package> baseline, IPackageSource[] sources, SourceContext? sourceContext, Func<Package, bool> isAdded, ProjectContext? projectContext, IReadOnlyList<Package> apiBaseline, CancellationToken cancellationToken)
    {
        // The public API of a package that was compiled from its projects is compared with the package of the release, whose dependencies are the other packages of the release.
        var apiBases = apiBaseline.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var options = new PackageComparisonOptions
        {
            BaseDependencySources = [.. apiBaseline.Count > 0 ? new[] { new PackageSet(apiBaseline) } : [], new PackageSet(baseline), .. sources],
            DependencySources = [new PackageSet(packages), .. sources],

            // The packages that are compared together share their version.
            SharedVersionPackageIds = packages.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };

        // A package of the baseline that was removed is told as removed.
        var notFound = baseline.Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase)) && projectContext?.Removed.Any(removed => string.Equals(removed.Id, x.Id, StringComparison.OrdinalIgnoreCase)) != true).ToList();
        return Finish(
            arguments,
            packages,
            package => baseline.FirstOrDefault(x => string.Equals(x.Id, package.Id, StringComparison.OrdinalIgnoreCase)) is { } basePackage
                ? PackageComparer.Compare(basePackage, package, options with { ToolAssembliesWithComparedSources = GetToolAssembliesWithComparedSources(package, sourceContext), ApiBase = apiBases.GetValueOrDefault(package.Id) }, cancellationToken)
                : null,
            notFound,
            sourceContext,
            isAdded,
            projectContext);
    }

    private static IReadOnlySet<string> GetToolAssembliesWithComparedSources(Package package, SourceContext? sourceContext)
    {
        // The changes of the sources tell what changed in the assemblies of a tool whose sources are in the repository, which differ in every build.
        return sourceContext?.Comparison.GetPackage(package.Id)?.ToolAssembliesWithSources is { } names ? names.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>();
    }

    private static int Finish(ToolArguments arguments, IReadOnlyList<Package> packages, Func<Package, PackageComparison?> compare, List<Package> notFound, SourceContext? sourceContext, Func<Package, bool> isAdded, ProjectContext? projectContext)
    {
        var results = new List<PackageResult>();
        var withoutBaseline = new List<Package>();
        foreach (var package in packages)
        {
            // A package without a base is a first release.
            if (compare(package) is not { } comparison)
            {
                withoutBaseline.Add(package);
                continue;
            }

            var sourceChanges = sourceContext?.Comparison.GetPackage(package.Id);
            if (sourceChanges != null)
            {
                comparison = SourceComparer.Combine(comparison, sourceChanges);
            }

            results.Add(new PackageResult(comparison, comparison.GetRequiredLevel(arguments.VersionsBelowOne)) { ChangedDeclarations = GetChangedDeclarations(comparison, sourceChanges) });
        }

        var repositoryLevel = RepositoryLevel.Get(results, withoutBaseline.Where(isAdded).ToList(), projectContext?.Removed ?? [], arguments.VersionsBelowOne, projectContext?.IsPrediction == true ? projectContext.DeclaredLevel : ChangeLevel.None);
        Report(results, withoutBaseline, notFound, sourceContext, repositoryLevel, projectContext);

        // The bump is the highest that the packages need, since the packages of a repository share their version. Without a baseline there is none, and nothing is written.
        // The bump is written before the result file, which can fail.
        if (repositoryLevel != null)
        {
            bumpOutput.WriteLine(Format(repositoryLevel.Bump));
        }

        if (arguments.ResultFilePath != null)
        {
            try
            {
                var resultFilePath = Path.GetFullPath(arguments.ResultFilePath);
                Directory.CreateDirectory(Path.GetDirectoryName(resultFilePath)!);
                using var stream = new FileStream(resultFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
                ResultWriter.Write(stream, arguments, results, withoutBaseline, notFound, sourceContext, repositoryLevel, projectContext);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                return Fail($"The result could not be written to '{arguments.ResultFilePath}': {exception.Message}");
            }
        }

        // A bump above the maximum, such as a minor bump of a hotfix, fails the run after everything else was written, so that the findings and the result tell why.
        if (repositoryLevel != null && !arguments.IsBumpAllowed(repositoryLevel.Bump) && arguments.MaxBump is { } maxBump)
        {
            var allowed = maxBump == ChangeLevel.None ? "allows no bump" : $"allows at most {DescribeBump(maxBump)}";
            var raisers = GetRaisers(results, repositoryLevel, projectContext, maxBump, arguments.VersionsBelowOne);
            var shown = string.Join("; ", raisers.Take(MaximumFilesInMessage));
            var more = raisers.Count > MaximumFilesInMessage ? $"; and {raisers.Count - MaximumFilesInMessage} more" : string.Empty;
            Diagnostics.WriteError(MaxBumpErrorCode, $"The changes need {DescribeBump(repositoryLevel.Bump)}, and --max-bump {Format(maxBump)} {allowed}: {shown}{more}.");
            return AboveMaxBump;
        }

        return Succeeded;
    }

    private static List<string> GetRaisers(List<PackageResult> results, RepositoryLevel repositoryLevel, ProjectContext? projectContext, ChangeLevel maxBump, VersionsBelowOne versionsBelowOne)
    {
        // What needs more than the maximum: the findings of each package with the bump that they need for its version, an added or a removed package, and a version that a project declares.
        var raisers = new List<string>();
        foreach (var result in results.Where(x => x.RequiredLevel > maxBump))
        {
            var package = result.Comparison.Package;
            foreach (var finding in result.Comparison.Findings.Where(x => VersionLevels.GetRequiredLevel(x.Level, package.Version, versionsBelowOne) > maxBump))
            {
                var location = finding.Location == null ? string.Empty : $" at {finding.Location}{(finding.Location.IsBeforeChange ? " before the change" : string.Empty)}";
                raisers.Add($"{finding.Rule.Id} {package.Id}{location}: {finding.Message.TrimEnd('.')}");
            }
        }

        foreach (var package in repositoryLevel.Added.Where(x => VersionLevels.GetRequiredLevel(VersioningRules.PackageAdded.Level, x.Version, versionsBelowOne) > maxBump))
        {
            raisers.Add($"{VersioningRules.PackageAdded.Id} {package.Id}: it was added to packages that were released before");
        }

        foreach (var package in repositoryLevel.Removed.Where(x => VersionLevels.GetRequiredLevel(VersioningRules.PackageRemoved.Level, x.Version, versionsBelowOne) > maxBump))
        {
            raisers.Add($"{VersioningRules.PackageRemoved.Id} {package.Id}: it is not packed anymore");
        }

        if (projectContext?.IsPrediction == true)
        {
            foreach (var (id, baseVersion, version, level) in projectContext.Declared.Where(x => x.Level > maxBump))
            {
                raisers.Add($"{id} declares the version {version.ToNormalizedString()}, {DescribeBump(level)} from {baseVersion.ToNormalizedString()}");
            }
        }

        return raisers;
    }

    private static void Report(List<PackageResult> results, List<Package> withoutBaseline, List<Package> notFound, SourceContext? sourceContext, RepositoryLevel? repositoryLevel, ProjectContext? projectContext)
    {
        if (sourceContext != null)
        {
            Console.Error.WriteLine($"The changes since {Describe(sourceContext.Base)}: {sourceContext.FileCount} changed {(sourceContext.FileCount == 1 ? "file" : "files")}.");
        }

        foreach (var result in results)
        {
            var comparison = result.Comparison;
            var belowOne = result.RequiredLevel != comparison.Level ? $", which need {DescribeBump(result.RequiredLevel)} below 1.0" : string.Empty;
            var apiAgainst = comparison.ApiBasePackage is { } apiBasePackage
                ? $" and its public API against {apiBasePackage}"
                : projectContext?.ComparesApiWithSources == true && comparison.IsApiCompared && comparison.Package.Frameworks.Count > 0 ? " and its public API against the one compiled from it" : string.Empty;
            var against = comparison.Package.IsFromProject ? $"its project at {Describe(sourceContext?.Base)}{apiAgainst}" : comparison.IsSourceBase ? $"the sources of {Describe(sourceContext?.Base)}" : comparison.BasePackage.Version.ToNormalizedString();
            Console.Error.WriteLine($"{Describe(comparison.Package)} against {against}: {DescribeLevel(comparison.Level)}{belowOne}.");
            foreach (var finding in comparison.Findings)
            {
                var where = new[] { finding.Assembly ?? string.Empty, string.Join(", ", finding.Frameworks) }.Where(x => x.Length > 0).ToArray();
                var location = finding.Location == null ? string.Empty : $" at {finding.Location}{(finding.Location.IsBeforeChange ? " before the change" : string.Empty)}";
                Console.Error.WriteLine($"  {finding.Rule.Id} {Format(finding.Level)}: {finding.Message}{(where.Length > 0 ? $" ({string.Join(", ", where)})" : string.Empty)}{location}");
            }

            // The public API of a package that was made from its project and could not be compiled is not compared.
            if (comparison.Package.IsFromProject && !comparison.IsApiCompared && comparison.Package.Frameworks.Count > 0)
            {
                var reason = comparison.ApiNote == null ? "The public API was not compared." : $"The public API was not compared: {comparison.ApiNote}.";
                Console.Error.WriteLine(result.ChangedDeclarations.Count == 0 ? $"  {reason}" : $"  {reason} These changed declarations may change it: {ListFiles(result.ChangedDeclarations)}.");
            }

            foreach (var note in comparison.Notes)
            {
                Diagnostics.WriteWarning(WarningCode, note);
            }

            var otherContracts = result.DescribeOtherContracts();
            if (otherContracts.Count > 0)
            {
                Diagnostics.WriteWarning(WarningCode, $"{comparison.Package} has more than its API, which is not compared, so its level is your call for {string.Join(" and ", otherContracts)}.");
            }

            foreach (var basePackage in new[] { comparison.BasePackage, comparison.ApiBasePackage }.OfType<Package>())
            {
                if (sourceContext?.Base is { } changeBase && basePackage.RepositoryCommit is { Length: > 0 } baseCommit && !changeBase.Id.StartsWith(baseCommit, StringComparison.OrdinalIgnoreCase) && !baseCommit.StartsWith(changeBase.Id, StringComparison.OrdinalIgnoreCase))
                {
                    Diagnostics.WriteWarning(WarningCode, $"{basePackage} was built from the commit {Shorten(baseCommit)}, and the changes of the sources are those since {Describe(changeBase)}, so a change between the two is not seen in the sources.");
                }
            }
        }

        foreach (var package in withoutBaseline)
        {
            var withoutBase = package.IsFromProject ? $"{Describe(package)} was not packed at {Describe(sourceContext?.Base)}" : $"{package} has no package in the baseline";
            Console.Error.WriteLine(repositoryLevel?.IsAdded(package) != true
                ? $"{withoutBase}, so it has no level: it is a first release."
                : $"{withoutBase}: it is a first release.{Environment.NewLine}  {VersioningRules.PackageAdded.Id} {Format(VersioningRules.PackageAdded.Level)}: {package.Id} was added to packages that were released before, which share their version.");
        }

        foreach (var package in repositoryLevel?.Removed ?? [])
        {
            Console.Error.WriteLine($"{package} was packed at {Describe(sourceContext?.Base)} and is not packed anymore: {package.Reason}.{Environment.NewLine}  {VersioningRules.PackageRemoved.Id} {Format(VersioningRules.PackageRemoved.Level)}: {package.Id} was removed from the packages that share their version, so its consumers get no new version of it.");
        }

        foreach (var package in notFound)
        {
            Console.Error.WriteLine($"{package} of the baseline is not among the packages, so it is not compared.");
        }

        if (sourceContext != null)
        {
            WriteProblems(sourceContext.Feeds);
            foreach (var note in sourceContext.Comparison.Notes)
            {
                Diagnostics.WriteWarning(WarningCode, note);
            }

            var unanalyzedFiles = sourceContext.Comparison.UnanalyzedFiles;
            if (unanalyzedFiles.Count > 0)
            {
                var subject = unanalyzedFiles.Count == 1 ? "1 changed path of what shipped assemblies are built from is" : $"{unanalyzedFiles.Count} changed paths of what shipped assemblies are built from are";
                Diagnostics.WriteWarning(WarningCode, $"{subject} neither C# sources nor packed files, such as a data file in the directory of a project or a submodule, so what {(unanalyzedFiles.Count == 1 ? "it changes" : "they change")} is not analyzed and taken to be a patch change (PA11): {ListFiles(unanalyzedFiles)}.");
            }

            var unshippedFiles = sourceContext.Comparison.UnshippedFiles;
            if (unshippedFiles.Count > 0)
            {
                var subject = unshippedFiles.Count == 1 ? "1 changed file is" : $"{unshippedFiles.Count} changed files are";
                Console.Error.WriteLine($"{subject} not shipped by any of the packages, which is no change (NO02): {ListFiles(unshippedFiles)}.");
            }
        }

        // The version that a project declares is the floor of the bump of a prediction, such as a major version that was raised by hand.
        if (projectContext?.IsPrediction == true)
        {
            foreach (var (id, baseVersion, version, level) in projectContext.Declared)
            {
                Console.Error.WriteLine($"{id} declares the version {version.ToNormalizedString()}, which is {DescribeBump(level)} from {baseVersion.ToNormalizedString()}, so the bump is at least that.");
            }
        }

        if (repositoryLevel != null)
        {
            var addedCount = repositoryLevel.Added.Count;
            var removedCount = repositoryLevel.Removed.Count;
            var others = new[]
            {
                addedCount == 0 ? null : $"{addedCount} added {(addedCount == 1 ? "package" : "packages")}",
                removedCount == 0 ? null : $"{removedCount} removed {(removedCount == 1 ? "package" : "packages")}",
            }.OfType<string>().ToList();
            var compared = $"{results.Count} {(results.Count == 1 ? "package" : "packages")} compared with {(projectContext?.IsPrediction == true ? (results.Count == 1 ? "its project at the base" : "their projects at the base") : "the baseline")}";
            var from = $"{string.Join(", ", new[] { compared }.Concat(others.SkipLast(1)))}{(others.Count > 0 ? $" and {others[^1]}" : string.Empty)}";
            Console.Error.WriteLine(repositoryLevel.IsRaisedByDeclaredLevel
                ? $"Versioning: the changes are {Format(repositoryLevel.Level)}, from {from}, and the version that the projects declare raises the bump to {DescribeBump(repositoryLevel.Bump)}."
                : $"Versioning: the changes are {Format(repositoryLevel.Level)} and need {DescribeBump(repositoryLevel.Bump)}, from {from}.");
        }

        // A package whose public API was not compared may have changed it with a changed declaration, which is taken to leave it as it is.
        var withoutApi = results.Where(x => x.Comparison.Package.IsFromProject && !x.Comparison.IsApiCompared && x.Comparison.Package.Frameworks.Count > 0).Select(x => x.Comparison.Package.Id).ToList();
        if (projectContext?.IsPrediction == true && withoutApi.Count > 0)
        {
            Diagnostics.WriteWarning(WarningCode, $"The bump is predicted from the projects before the build, and the public API of {ListFiles(withoutApi)} was not compared: a changed declaration is taken to leave the API as it is.");
        }
    }

    private static (string[] Files, string[] Directories) GetExcludedPaths(ToolArguments arguments, IEnumerable<Package> packages)
    {
        // The files that the packages were read from are left out, and not the directories they are in, which can hold sources as well, such as the root of the repository.
        // An extracted package is a directory of its own. The paths are those git gives, which are without links.
        var physicalPath = new PhysicalPath();
        var files = new List<string>();
        var directories = new List<string>();
        if (arguments.ResultFilePath != null)
        {
            files.Add(physicalPath.GetFile(arguments.ResultFilePath));
        }

        foreach (var source in packages.Select(x => x.Source).Distinct(PathComparer))
        {
            if (Directory.Exists(source))
            {
                directories.Add(physicalPath.GetDirectory(source));
            }
            else
            {
                var path = physicalPath.GetFile(source);
                files.Add(path);
                files.Add(Path.ChangeExtension(path, SymbolsPackageExtension));
            }
        }

        return (files.ToArray(), directories.ToArray());
    }

    private static List<string> GetSettingsDirectories(PackageSourceChanges? sourceChanges, string repositoryDirectory)
    {
        var projectFilePaths = sourceChanges?.ProjectFilePaths ?? ValueArray<string>.Empty;
        return projectFilePaths.Count == 0 ? [repositoryDirectory] : projectFilePaths.Select(ReleaseBaseline.GetSettingsDirectory).Distinct(PathComparer).ToList();
    }

    private static bool IsProjectAddedSinceBase(string packageId, string rootDirectory, ChangeSet changeSet)
    {
        // A package without assemblies, such as one that only brings others or a tool, is packed by the project with its name. When it is not found, whether the package is new is not known.
        var physicalPath = new PhysicalPath();
        return BuildOutputReader.FindProjectFile(rootDirectory, packageId) is { } projectFilePath
            && changeSet.FileChanges.Any(x => x is AddedFile && PathComparer.Equals(physicalPath.GetFile(x.Path), physicalPath.GetFile(projectFilePath)));
    }

    private static NuGetVersion? GetVersion(ValueArray<ChangeBase> bases)
    {
        // The name of the tag of a release ends with its version, which starts with a number followed by a dot and another number, such as 17.0.0 in v.17.0.0 or 1.0.0 in Http2-v1.0.0.
        // A name with the syntax of a revision, such as HEAD~1, is no tag, and a short commit id or a date has no such number.
        foreach (var changeBase in bases)
        {
            var name = changeBase.Name ?? string.Empty;
            if (name.IndexOfAny(RevisionCharacters) >= 0 || name.Contains("@{", StringComparison.Ordinal))
            {
                continue;
            }

            for (var index = 0; index < name.Length; index++)
            {
                // A number starts where no digit, or digit and dot, comes before it, so that 0.0 in 1.0.0 is not taken for a version of its own.
                var isInNumber = index > 0 && (char.IsAsciiDigit(name[index - 1]) || (name[index - 1] == '.' && index > 1 && char.IsAsciiDigit(name[index - 2])));
                if (char.IsAsciiDigit(name[index]) && !isInNumber && StartsWithDottedNumber(name, index) && NuGetVersion.TryParse(name[index..], out var version))
                {
                    return version;
                }
            }
        }

        return null;
    }

    private static bool StartsWithDottedNumber(string text, int index)
    {
        var end = index;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return end + 1 < text.Length && text[end] == '.' && char.IsAsciiDigit(text[end + 1]);
    }

    private static string Describe(Package package)
    {
        // A package that was made from its project has the version of the base, which it is not built with yet.
        return package.IsFromProject ? package.Id : package.ToString();
    }

    private static string Describe(ChangeBase? changeBase)
    {
        if (changeBase == null)
        {
            return "the base";
        }

        return changeBase.Name == null ? Shorten(changeBase.Id) : $"{changeBase.Name} ({Shorten(changeBase.Id)})";
    }

    private static string Shorten(string commit)
    {
        return commit.Length > ShortCommitLength ? commit[..ShortCommitLength] : commit;
    }

    private static string ListFiles(IReadOnlyList<string> files)
    {
        var names = string.Join(", ", files.Take(MaximumFilesInMessage));
        return files.Count > MaximumFilesInMessage ? $"{names} and {files.Count - MaximumFilesInMessage} more" : names;
    }

    private static void WriteProblems(IEnumerable<NuGetFeeds> feeds)
    {
        foreach (var problem in feeds.SelectMany(x => x.Problems).Distinct(StringComparer.Ordinal))
        {
            Diagnostics.WriteWarning(WarningCode, problem);
        }
    }

    private static string Format(ChangeLevel level)
    {
        return level.ToString().ToLowerInvariant();
    }

    private static string DescribeLevel(ChangeLevel level)
    {
        return level == ChangeLevel.None ? "no change that the comparison sees" : $"{Format(level)} changes";
    }

    private static string DescribeBump(ChangeLevel level)
    {
        return level == ChangeLevel.None ? "no bump" : $"a {Format(level)} bump";
    }

    private static int Fail(string message)
    {
        Diagnostics.WriteError(ErrorCode, message);
        return Failed;
    }

    /// <summary>
    /// The projects as they are and, when there is a base, as they were at the base, with the packages that they would be packed into.
    /// </summary>
    /// <param name="Head">The projects as they are, with those they reference.</param>
    /// <param name="Base">The projects at the base, with those they reference, or <c>null</c> when there is no base.</param>
    /// <param name="BaseDirectory">The directory of the copy of the base, which is deleted by now unless <see cref="Tree"/> keeps it, or <c>null</c> when there is no base.</param>
    /// <param name="HeadPackages">The packages of the projects as they are.</param>
    /// <param name="BasePackages">The packages of the projects at the base, or <c>null</c> when there is no base.</param>
    /// <param name="Notes">What differs between the evaluations besides the changes, such as the global.json files that the base is evaluated with.</param>
    private sealed record ProjectSides(IReadOnlyList<EvaluatedProject> Head, IReadOnlyList<EvaluatedProject>? Base, string? BaseDirectory, ValueArray<Package> HeadPackages, ValueArray<Package>? BasePackages, IReadOnlyList<string> Notes)
    {
        /// <summary>
        /// Gets the projects with those at the base that they are compared with, or <c>null</c> when there is no base.
        /// </summary>
        public ProjectPairs? Pairs { get; init; }

        /// <summary>
        /// Gets the copy of the base, when it was kept for compiling the projects at the base, which the caller deletes; otherwise <c>null</c>.
        /// </summary>
        public BaseTree? Tree { get; init; }
    }

    /// <summary>
    /// The projects at the base whose public API is compiled to compare that of the projects with, see <c>--base sources</c>.
    /// </summary>
    /// <param name="Tree">The copy of the base, which the projects are restored and compiled in.</param>
    /// <param name="Description">How the base is described in a message.</param>
    /// <param name="RelativeDirectory">The directory of the projects relative to the root of the repository, where the copy is restored, so that it reads the NuGet.Config files that a restore of the projects reads.</param>
    /// <param name="Packages">The packages of the projects at the base.</param>
    /// <param name="ComparedPackages">Those whose public API is compared.</param>
    private sealed record BaseSources(BaseTree Tree, string Description, string RelativeDirectory, ValueArray<Package> Packages, IReadOnlyList<Package> ComparedPackages);
}
