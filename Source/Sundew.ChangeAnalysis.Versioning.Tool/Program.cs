// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.ToolHost;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Projects;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// Tells whether the changes since the last release are major, minor or patch changes, and checks the versions of the packages against them:
/// the packages of the build are compared with those of the release, and the changes of the sources since the release tell what changed without changing the API.
/// The bump that the version needs goes to the standard output on its own, and everything else to the standard error, so that the output can be used as it is, such as by a tool that computes the version.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Failed = 1;
    private const string ErrorCode = "SVA1001";
    private const string WarningCode = "SVA1003";
    private const string SymbolsPackageExtension = ".snupkg";
    private const int MaximumFilesInMessage = 5;
    private const int ShortCommitLength = 7;
    private const string NuGetConfigFileName = "NuGet.Config";
    private static readonly char[] RevisionCharacters = ['~', '^', ':'];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly ToolDiagnostics Diagnostics = new("Sundew.ChangeAnalysis.Versioning", Console.Error);

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments, see <see cref="ToolArguments.Usage"/>.</param>
    /// <returns>Zero when the comparison ran, and one when it could not run.</returns>
    public static async Task<int> Main(string[] args)
    {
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
                var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath, null, null, null, null, cancellationToken).ConfigureAwait(false);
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

        // Without packages of a release, the packages are compared with their sources as they were at the base.
        var foundVersion = GetVersion(changeSet.Bases);

        // The projects at the base tell which of its packages are not packed anymore, unless a package of the build has the id.
        ProjectContext? projectContext = null;
        if (arguments.ProjectsPath != null)
        {
            if (changeSource is not ITreeSource treeSource)
            {
                return Fail($"The change source '{scheme}' cannot give the files of the base of its changes, so the projects at the base cannot be evaluated for --projects.");
            }

            var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath, rootDirectory, treeSource, changeBase, foundVersion, cancellationToken).ConfigureAwait(false);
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
        var feedsByDirectory = new Dictionary<string, NuGetFeeds>(PathComparer);
        try
        {
            foreach (var directory in settingsDirectories.Values.SelectMany(x => x).Distinct(PathComparer))
            {
                if (!NuGetFeeds.Create(directory, Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N")), cancellationToken).TryGet(out var directoryFeeds, out var feedsError))
                {
                    return Fail(feedsError);
                }

                feedsByDirectory.Add(directory, directoryFeeds);
            }

            var feeds = feedsByDirectory.Values.ToList();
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
                return Fail($"The base {Describe(changeBase)} of the changes has no version in its name, so which packages consumers have is not known: give them with --baseline, name the tag of a release with --since tag:<pattern>, or compare with the sources with --base sources.");
            }

            // The packages of a release are those of its version. A package whose projects were all added since is new, and the release did not have it,
            // and so is one that no source has any version of, unless a project of it was there at the base.
            var foundBaseline = new List<Package>();
            var missing = new List<string>();
            var versionRange = new VersionRange(baseVersion, true, baseVersion, true);
            foreach (var package in packages)
            {
                // The sources of a restore of each project of the package, the one that packs it first.
                var packageFeeds = settingsDirectories[package.Id].Select(x => feedsByDirectory[x]).ToList();
                var sourceChanges = sourceComparison.GetPackage(package.Id);
                if ((globalPackages.Find(package.Id, versionRange) ?? packageFeeds.Select(x => x.Find(package.Id, versionRange)).FirstOrDefault(x => x != null)) is { } basePackage)
                {
                    foundBaseline.Add(basePackage);
                }
                else if (sourceChanges is { IsAddedSinceBase: true, HasProjectFromBase: false })
                {
                    continue;
                }
                else if (sourceChanges?.HasProjectFromBase != true && !globalPackages.Contains(package.Id) && packageFeeds.All(x => x.IsUnknown(package.Id)))
                {
                    Diagnostics.WriteWarning(WarningCode, $"{package.Id} is in neither the global packages folder nor the NuGet sources of the repository ({DescribeSources(packageFeeds)}), and no project of it is known to have been there at {Describe(changeBase)}, so it is taken to be new since then.");
                }
                else
                {
                    missing.Add($"{package.Id} {baseVersion.ToNormalizedString()}");
                }
            }

            if (missing.Count > 0)
            {
                WriteProblems(feeds);
                var sourceNames = DescribeSources(feeds);
                return Fail($"The packages of {Describe(changeBase)} are not found: {string.Join(", ", missing)} {(missing.Count == 1 ? "is" : "are")} in neither the global packages folder nor the NuGet sources of the repository ({sourceNames}). Give them with --baseline, or compare with the sources with --base sources.");
            }

            // A package of the release that was not found was taken to be new above.
            return Finish(arguments, packages, foundBaseline, [globalPackages, .. feeds], sourceContext, _ => true, projectContext, cancellationToken);
        }
        finally
        {
            foreach (var directoryFeeds in feedsByDirectory.Values)
            {
                directoryFeeds.Dispose();
            }
        }
    }

    private static async Task<int> PredictAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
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
        var baseVersion = changeSet == null ? null : GetVersion(changeSet.Bases);
        var sidesResult = await EvaluateProjectsAsync(arguments.ProjectsPath!, rootDirectory, treeSource, changeBase, baseVersion, cancellationToken).ConfigureAwait(false);
        if (!sidesResult.TryGet(out var sides, out var sidesError))
        {
            return Fail(sidesError);
        }

        WriteProjectNotes(sides, null);
        var packages = sides.HeadPackages;
        var baseline = sides.BasePackages ?? ValueArray<Package>.Empty;

        // A version that a project declares is the floor of the bump, against the version of the release, or against the version that the project declared at the base when the base has none.
        // Only a version that was changed since the base counts: a project that declares none evaluates to the default of the SDK, 1.0.0, on both sides, and so does one whose version
        // is set by the build, such as from a tag, which cannot be told apart from a version that the project declares. A project that was added since has no version to compare with.
        // The declared level is a level of the version itself, which a version below 1.0 does not shift: 1.0.0 after 0.3.0 is a major version, as it says.
        var declared = new List<(string Id, NuGetVersion BaseVersion, NuGetVersion Version, ChangeLevel Level)>();
        if (sides.Base != null)
        {
            foreach (var project in sides.Head.Where(x => x.IsGiven && x.IsPackable))
            {
                var baseProject = sides.Base.FirstOrDefault(x => x.IsGiven && x.IsPackable && string.Equals(x.PackageId, project.PackageId, StringComparison.OrdinalIgnoreCase));
                if (project.Version is not { } version || baseProject?.Version is not { } baseDeclaredVersion || VersionComparer.VersionRelease.Equals(version, baseDeclaredVersion))
                {
                    continue;
                }

                var declaredBaseVersion = baseVersion ?? baseDeclaredVersion;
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

        // The packages of the projects map the changed files to the packages as the debug information of a build does, and their API is not compared.
        var sourceComparison = SourceComparer.Compare(changeSet, packages, new SourceComparisonOptions(rootDirectory) { ComparesPackages = true, ComparesApi = false }, cancellationToken);
        var sourceContext = new SourceContext(changeBase, changeSet.FileChanges.Count, sourceComparison, []);
        var baseIds = baseline.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Finish(arguments, packages, baseline, [], sourceContext, package => !baseIds.Contains(package.Id), projectContext, cancellationToken);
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

    private static async Task<R<ProjectSides, string>> EvaluateProjectsAsync(string projectsPath, string? rootDirectory, ITreeSource? treeSource, ChangeBase? changeBase, NuGetVersion? baseVersion, CancellationToken cancellationToken)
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
        var headVersions = head.Where(x => x.IsGiven && x.IsPackable).GroupBy(x => x.PackageId, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Version, StringComparer.OrdinalIgnoreCase);
        var defaultVersion = new NuGetVersion(1, 0, 0);
        var headPackages = ProjectPackages.Create(head, x => baseVersion ?? x.Version ?? defaultVersion);
        if (changeBase == null || treeSource == null || relativePath == null)
        {
            return R.Success(new ProjectSides(head, null, null, headPackages, null, notes));
        }

        var description = Describe(changeBase);
        var treeResult = await BaseTree.WriteAsync(treeSource, changeBase, description, rootDirectory!, cancellationToken).ConfigureAwait(false);
        if (!treeResult.TryGet(out var tree, out var treeError))
        {
            return R.Error(treeError);
        }

        using (tree)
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
            var basePackages = ProjectPackages.Create(baseProjects, x => baseVersion ?? headVersions.GetValueOrDefault(x.PackageId) ?? x.Version ?? defaultVersion);
            return R.Success(new ProjectSides(head, baseProjects, tree.Directory, headPackages, basePackages, notes));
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

    private static IReadOnlyList<string> GetChangedDeclarations(Package package, PackageSourceChanges? sourceChanges)
    {
        // The declarations whose changes the sources tell, which the API of a package that was made from its project may have changed.
        return !package.IsFromProject || sourceChanges == null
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
        var options = new PackageComparisonOptions
        {
            BaseDependencySources = [new PackageSet(baseline), .. sources],
            DependencySources = [new PackageSet(packages), .. sources],

            // The packages that are compared together share their version.
            SharedVersionPackageIds = packages.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase),

            // The packages of a prediction were made from their projects, which have no assemblies.
            ComparesApi = projectContext?.IsPrediction != true,
        };

        // A package of the baseline that was removed is told as removed.
        var notFound = baseline.Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase)) && projectContext?.Removed.Any(removed => string.Equals(removed.Id, x.Id, StringComparison.OrdinalIgnoreCase)) != true).ToList();
        return Finish(
            arguments,
            packages,
            package => baseline.FirstOrDefault(x => string.Equals(x.Id, package.Id, StringComparison.OrdinalIgnoreCase)) is { } basePackage
                ? PackageComparer.Compare(basePackage, package, options with { ToolAssembliesWithComparedSources = GetToolAssembliesWithComparedSources(package, sourceContext) }, cancellationToken)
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

            results.Add(new PackageResult(comparison, comparison.GetRequiredLevel(arguments.VersionsBelowOne)) { ChangedDeclarations = GetChangedDeclarations(package, sourceChanges) });
        }

        var repositoryLevel = RepositoryLevel.Get(results, withoutBaseline.Where(isAdded).ToList(), projectContext?.Removed ?? [], arguments.VersionsBelowOne, projectContext?.IsPrediction == true ? projectContext.DeclaredLevel : ChangeLevel.None);
        Report(results, withoutBaseline, notFound, sourceContext, repositoryLevel, projectContext);

        // The bump is the highest that the packages need, since the packages of a repository share their version. Without a baseline there is none, and nothing is written.
        // The bump is written before the result file, which can fail.
        if (repositoryLevel != null)
        {
            Console.Out.WriteLine(Format(repositoryLevel.Bump));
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

        return Succeeded;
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
            var against = comparison.Package.IsFromProject ? $"its project at {Describe(sourceContext?.Base)}" : comparison.IsSourceBase ? $"the sources of {Describe(sourceContext?.Base)}" : comparison.BasePackage.Version.ToNormalizedString();
            Console.Error.WriteLine($"{Describe(comparison.Package)} against {against}: {DescribeLevel(comparison.Level)}{belowOne}.");
            foreach (var finding in comparison.Findings)
            {
                var where = new[] { finding.Assembly ?? string.Empty, string.Join(", ", finding.Frameworks) }.Where(x => x.Length > 0).ToArray();
                var location = finding.Location == null ? string.Empty : $" at {finding.Location}{(finding.Location.IsBeforeChange ? " before the change" : string.Empty)}";
                Console.Error.WriteLine($"  {finding.Rule.Id} {Format(finding.Level)}: {finding.Message}{(where.Length > 0 ? $" ({string.Join(", ", where)})" : string.Empty)}{location}");
            }

            // The public API of a package that was made from its project is not compared, which the packages of the build are for.
            if (comparison.Package.IsFromProject)
            {
                Console.Error.WriteLine(result.ChangedDeclarations.Count == 0
                    ? "  The public API was not compared: sva --packages compares it after the build."
                    : $"  The public API was not compared: sva --packages compares it after the build, which tells whether these changed declarations changed it: {ListFiles(result.ChangedDeclarations)}.");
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

            if (sourceContext?.Base is { } changeBase && comparison.BasePackage.RepositoryCommit is { Length: > 0 } baseCommit && !changeBase.Id.StartsWith(baseCommit, StringComparison.OrdinalIgnoreCase) && !baseCommit.StartsWith(changeBase.Id, StringComparison.OrdinalIgnoreCase))
            {
                Diagnostics.WriteWarning(WarningCode, $"{comparison.BasePackage} was built from the commit {Shorten(baseCommit)}, and the changes of the sources are those since {Describe(changeBase)}, so a change between the two is not seen in the sources.");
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
            if (projectContext?.IsPrediction == true && repositoryLevel.GetNextVersion(projectContext.BaseVersion) is { } nextVersion)
            {
                Console.Error.WriteLine($"The next version is {nextVersion.ToNormalizedString()}.");
            }
        }

        if (projectContext?.IsPrediction == true)
        {
            Diagnostics.WriteWarning(WarningCode, "The bump is predicted from the projects before the build, without the public API, which takes the assemblies: a changed declaration is taken to leave the API as it is. Compare the packages of the build with sva --packages to verify it before the release.");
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
        return projectFilePaths.Count == 0 ? [repositoryDirectory] : projectFilePaths.Select(GetSettingsDirectory).Distinct(PathComparer).ToList();
    }

    private static bool IsProjectAddedSinceBase(string packageId, string rootDirectory, ChangeSet changeSet)
    {
        // A package without assemblies, such as one that only brings others or a tool, is packed by the project with its name. When it is not found, whether the package is new is not known.
        var physicalPath = new PhysicalPath();
        return BuildOutputReader.FindProjectFile(rootDirectory, packageId) is { } projectFilePath
            && changeSet.FileChanges.Any(x => x is AddedFile && PathComparer.Equals(physicalPath.GetFile(x.Path), physicalPath.GetFile(projectFilePath)));
    }

    private static string GetSettingsDirectory(string projectFilePath)
    {
        // A restore of a project reads the NuGet.Config files of its directory and of those above it, so projects whose nearest one is the same use the same sources.
        var projectDirectory = Path.GetDirectoryName(projectFilePath)!;
        for (var directory = projectDirectory; directory != null; directory = Path.GetDirectoryName(directory))
        {
            try
            {
                if (Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any(x => string.Equals(Path.GetFileName(x), NuGetConfigFileName, StringComparison.OrdinalIgnoreCase)))
                {
                    return directory;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A directory that cannot be read is passed over, as a restore would.
            }
        }

        return projectDirectory;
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

    private static string DescribeSources(IEnumerable<NuGetFeeds> feeds)
    {
        var sources = feeds.SelectMany(x => x.SourceNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return sources.Count == 0 ? "it has none" : string.Join(", ", sources);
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
    /// <param name="BaseDirectory">The directory of the copy of the base, which is deleted by now, or <c>null</c> when there is no base.</param>
    /// <param name="HeadPackages">The packages of the projects as they are.</param>
    /// <param name="BasePackages">The packages of the projects at the base, or <c>null</c> when there is no base.</param>
    /// <param name="Notes">What differs between the evaluations besides the changes, such as the global.json files that the base is evaluated with.</param>
    private sealed record ProjectSides(IReadOnlyList<EvaluatedProject> Head, IReadOnlyList<EvaluatedProject>? Base, string? BaseDirectory, ValueArray<Package> HeadPackages, ValueArray<Package>? BasePackages, IReadOnlyList<string> Notes);
}
