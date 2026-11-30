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
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.ToolHost;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// Tells whether the changes since the last release are major, minor or patch changes, and checks the versions of the packages against them:
/// the packages of the build are compared with those of the release, and the changes of the sources since the release tell what changed without changing the API.
/// The level goes to the standard output on its own, and everything else to the standard error, so that the output can be used as it is.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Failed = 1;
    private const int VersionTooLow = 2;
    private const string ErrorCode = "SVA1001";
    private const string VersionErrorCode = "SVA1002";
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
    /// <returns>Zero when the comparison ran, one when it could not run, and two when <c>--check</c> found a version that is too low.</returns>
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
        if (!PackageReader.Read(arguments.PackagesPath).TryGet(out var packages, out var packagesError))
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

            // The packages that a repository builds depend on each other, and the ones on each side are the versions that go together.
            return Finish(arguments, packages, packageBaseline, [globalPackages], null, cancellationToken);
        }

        // The plugins are chosen before anything is read from the repository, so that a wrong option fails at once.
        if (!PluginCatalog.Create([typeof(GitChangeSourcePlugin).Assembly], [PluginKind.ChangeSource], arguments.PluginPaths).TryGet(out var catalog, out var catalogError))
        {
            return Fail(catalogError);
        }

        var (scheme, value) = arguments.ChangeSource;
        if (!catalog.GetChangeSource(scheme).TryGet(out var changeSourcePlugin, out var changeSourcePluginError))
        {
            return Fail(changeSourcePluginError);
        }

        if (!changeSourcePlugin.Create(value, arguments.RepositoryPath).TryGet(out var changeSource, out var changeSourceCreateError))
        {
            return Fail(changeSourceCreateError);
        }

        if (changeSourcePlugin.GetRootDirectory(arguments.RepositoryPath) is not { } rootDirectory)
        {
            return Fail($"The path '{Path.GetFullPath(arguments.RepositoryPath)}' is not inside a repository that the change source '{scheme}' knows, so the sources of the packages are not known.");
        }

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
                return Finish(arguments, packages, givenBaseline, [globalPackages, .. feeds], sourceContext, cancellationToken);
            }

            if (isSourceBase)
            {
                if (foundVersion == null && arguments.Check)
                {
                    Diagnostics.WriteWarning(WarningCode, $"The base {Describe(changeBase)} of the changes has no version in its name, so the versions of the packages are not checked.");
                }

                // A package whose projects were added since is a first release, and so is one with nothing to compile whose project was not there at the base, such as a tool.
                var sourceBaseOptions = new SourceBaseOptions(rootDirectory) { BaseVersion = foundVersion, BaseCommit = changeBase?.Id };
                return Finish(
                    arguments,
                    packages,
                    package => sourceComparison.GetPackage(package.Id) is var sourceChanges && (sourceChanges is { IsAddedSinceBase: true, HasProjectFromBase: false } || (sourceChanges?.HasProjectFromBase != true && !package.DebugInformation.Any(x => x.CompilationInputs.CanCompile) && IsProjectAddedSinceBase(package.Id, rootDirectory, changeSet)))
                        ? null
                        : SourceBaseComparer.Compare(package, changeSet, sourceBaseOptions, sourceChanges, cancellationToken),
                    [],
                    sourceContext);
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

            return Finish(arguments, packages, foundBaseline, [globalPackages, .. feeds], sourceContext, cancellationToken);
        }
        finally
        {
            foreach (var directoryFeeds in feedsByDirectory.Values)
            {
                directoryFeeds.Dispose();
            }
        }
    }

    private static int Finish(ToolArguments arguments, IReadOnlyList<Package> packages, IReadOnlyList<Package> baseline, IPackageSource[] sources, SourceContext? sourceContext, CancellationToken cancellationToken)
    {
        var options = new PackageComparisonOptions
        {
            BaseDependencySources = [new PackageSet(baseline), .. sources],
            DependencySources = [new PackageSet(packages), .. sources],
        };

        var notFound = baseline.Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase))).ToList();
        return Finish(
            arguments,
            packages,
            package => baseline.FirstOrDefault(x => string.Equals(x.Id, package.Id, StringComparison.OrdinalIgnoreCase)) is { } basePackage ? PackageComparer.Compare(basePackage, package, options, cancellationToken) : null,
            notFound,
            sourceContext);
    }

    private static int Finish(ToolArguments arguments, IReadOnlyList<Package> packages, Func<Package, PackageComparison?> compare, List<Package> notFound, SourceContext? sourceContext)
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

            if (sourceContext?.Comparison.GetPackage(package.Id) is { } sourceChanges)
            {
                comparison = SourceComparer.Combine(comparison, sourceChanges);
            }

            results.Add(new PackageResult(comparison, comparison.GetRequiredLevel(arguments.VersionsBelowOne)));
        }

        Report(results, withoutBaseline, notFound, sourceContext);

        // Without a baseline there is no level, and nothing is written. The level is written before the result file, which can fail.
        if (results.Count > 0)
        {
            Console.Out.WriteLine(Format(results.Max(x => x.Comparison.Level)));
        }

        if (arguments.ResultFilePath != null)
        {
            try
            {
                var resultFilePath = Path.GetFullPath(arguments.ResultFilePath);
                Directory.CreateDirectory(Path.GetDirectoryName(resultFilePath)!);
                using var stream = new FileStream(resultFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
                ResultWriter.Write(stream, arguments, results, withoutBaseline, notFound, sourceContext);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                return Fail($"The result could not be written to '{arguments.ResultFilePath}': {exception.Message}");
            }
        }

        if (!arguments.Check)
        {
            return Succeeded;
        }

        var tooLow = results.Where(x => !x.IsVersionHighEnough).ToList();
        foreach (var result in tooLow)
        {
            var comparison = result.Comparison;
            Diagnostics.WriteError(
                VersionErrorCode,
                $"The version {comparison.Package.Version.ToNormalizedString()} of {comparison.Package.Id} declares {DescribeDeclared(comparison.DeclaredLevel)} against {comparison.BasePackage.Version.ToNormalizedString()}, and its changes need {DescribeDeclared(result.RequiredLevel)}: raise the version to {result.SuggestedVersion}.");
        }

        return tooLow.Count > 0 ? VersionTooLow : Succeeded;
    }

    private static void Report(List<PackageResult> results, List<Package> withoutBaseline, List<Package> notFound, SourceContext? sourceContext)
    {
        if (sourceContext != null)
        {
            Console.Error.WriteLine($"The changes since {Describe(sourceContext.Base)}: {sourceContext.FileCount} changed {(sourceContext.FileCount == 1 ? "file" : "files")}.");
        }

        foreach (var result in results)
        {
            var comparison = result.Comparison;
            var belowOne = result.RequiredLevel != comparison.Level ? $", which needs {DescribeDeclared(result.RequiredLevel)} below 1.0" : string.Empty;
            var against = comparison.IsSourceBase ? $"the sources of {Describe(sourceContext?.Base)}" : comparison.BasePackage.Version.ToNormalizedString();
            var declared = comparison.IsBaseVersionKnown ? $"; the version declares {DescribeDeclared(comparison.DeclaredLevel)}" : string.Empty;
            Console.Error.WriteLine($"{comparison.Package} against {against}: {DescribeLevel(comparison.Level)}{belowOne}{declared}.");
            foreach (var finding in comparison.Findings)
            {
                var where = new[] { finding.Assembly ?? string.Empty, string.Join(", ", finding.Frameworks) }.Where(x => x.Length > 0).ToArray();
                var location = finding.Location == null ? string.Empty : $" at {finding.Location}{(finding.Location.IsBeforeChange ? " before the change" : string.Empty)}";
                Console.Error.WriteLine($"  {finding.Rule.Id} {Format(finding.Level)}: {finding.Message}{(where.Length > 0 ? $" ({string.Join(", ", where)})" : string.Empty)}{location}");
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
            Console.Error.WriteLine($"{package} has no package in the baseline, so it has no level: it is a first release.");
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
                var subject = unanalyzedFiles.Count == 1 ? "1 changed file in the directory of a shipped project is" : $"{unanalyzedFiles.Count} changed files in the directories of shipped projects are";
                Diagnostics.WriteWarning(WarningCode, $"{subject} neither C# sources nor compared as packed files, so what {(unanalyzedFiles.Count == 1 ? "it changes" : "they change")} is not analyzed: {ListFiles(unanalyzedFiles)}.");
            }

            var unshippedFiles = sourceContext.Comparison.UnshippedFiles;
            if (unshippedFiles.Count > 0)
            {
                var subject = unshippedFiles.Count == 1 ? "1 changed file is" : $"{unshippedFiles.Count} changed files are";
                Console.Error.WriteLine($"{subject} not shipped by any of the packages, which is no change (NO02): {ListFiles(unshippedFiles)}.");
            }
        }

        if (results.Count > 0)
        {
            Console.Error.WriteLine($"Versioning: the changes are {Format(results.Max(x => x.Comparison.Level))}, from {results.Count} {(results.Count == 1 ? "package" : "packages")} compared with the baseline.");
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

    private static string ListFiles(ValueArray<string> files)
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

    private static string DescribeDeclared(ChangeLevel level)
    {
        return level == ChangeLevel.None ? "no change" : $"a {Format(level)} change";
    }

    private static int Fail(string message)
    {
        Diagnostics.WriteError(ErrorCode, message);
        return Failed;
    }
}
