// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;
using Sundew.ChangeAnalysis.Impact.TUnit;
using Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// Lists the tests that are impacted by the changes of a repository since a commit, from the assemblies that a build compiled.
/// The tests go to the standard output, one on each line, and everything else to the standard error, so that the output can be used as it is.
/// The changes come from a change source plugin and the tests from an entry point plugin; git and TUnit are part of the tool.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Failed = 1;
    private const string ErrorCode = "SIA1001";
    private const string WarningCode = "SIA1003";
    private const string SourceFileExtension = ".cs";
    private const int MaximumFilesInMessage = 5;
    private const string ResponseFileOption = "--response-file";
    private static readonly ToolDiagnostics Diagnostics = new("Sundew.ChangeAnalysis.Impact", Console.Error);

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments, see <see cref="ToolArguments.Usage"/>.</param>
    /// <returns>Zero when the analysis ran, whatever it found, and one when it could not run.</returns>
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
            return Fail("The analysis was canceled.");
        }
    }

    private static async Task<int> RunAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        // A run that fails leaves no file of an earlier run, which a runner would otherwise use as if it were the result of this one.
        DeleteOutputFile(arguments.ResultFilePath);
        DeleteOutputFile(arguments.ResponseFilePath);

        // The plugins are chosen before anything is loaded, so that a wrong option fails at once.
        if (!PluginCatalog.Create([typeof(GitChangeSourcePlugin).Assembly, typeof(TUnitEntryPointPlugin).Assembly], [PluginKind.ChangeSource, EntryPointPlugins.Kind], arguments.PluginPaths).TryGet(out var catalog, out var catalogError))
        {
            return Fail(catalogError);
        }

        var (entryPointPluginName, entryPointPluginValue) = arguments.EntryPointPlugin;
        if (!catalog.GetEntryPoints(entryPointPluginName, Path.GetFullPath(arguments.AssemblyDirectory)).TryGet(out var entryPointPlugin, out var entryPointError))
        {
            return Fail(entryPointError);
        }

        if (entryPointPluginValue != null && !entryPointPlugin.Create(entryPointPluginValue).TryGet(out entryPointPlugin, out var entryPointValueError))
        {
            return Fail($"{ToolArguments.EntryPointsOption} {arguments.EntryPoints}: {entryPointValueError}");
        }

        var entryPointPluginDescription = entryPointPluginName ?? entryPointPlugin.GetType().Name;
        if (arguments.ResponseFilePath != null && entryPointPlugin.GetRunOptions(null, []) == null)
        {
            return Fail(NoResponseFile(entryPointPluginDescription));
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

        // The rules that make every test impacted are read before anything is loaded, so that a file that is not valid fails at once.
        // A change source that does not know the root of the repository finds its changes from the repository path, so the rules are read from there and their paths are relative to it.
        var rootDirectory = changeSourcePlugin.GetRootDirectory(arguments.RepositoryPath);
        var ruleRootDirectory = rootDirectory ?? (Directory.Exists(arguments.RepositoryPath) ? Path.GetFullPath(arguments.RepositoryPath) : Path.GetDirectoryName(Path.GetFullPath(arguments.RepositoryPath)));
        var configurationRules = ImmutableArray<ImpactAllRule>.Empty;
        if (arguments.ReadsConfiguration && !ImpactAllConfiguration.Read(ruleRootDirectory).TryGet(out configurationRules, out var configurationError))
        {
            return Fail(configurationError);
        }

        ImpactAllRule[] impactAllRules = [.. configurationRules, .. arguments.ImpactAllRules.IsDefault ? [] : arguments.ImpactAllRules];

        // The files the tool writes and the file it is given for the entry points, such as the tests that TUnit discovered, are not changes of the code, wherever they are.
        string[] excludedPaths = new[] { arguments.ResultFilePath, arguments.ResponseFilePath, entryPointPluginValue != null && File.Exists(entryPointPluginValue) ? entryPointPluginValue : null }.OfType<string>().ToArray();
        var changesResult = await new ExcludingChangeSource(changeSource, excludedPaths).GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!changesResult.TryGet(out var changeSet, out var changeSourceError))
        {
            return Fail(changeSourceError.Message);
        }

        // The rules that make every test impacted need the changes and what the build output tells of its projects, but not the analysis, so they are checked before the assemblies are loaded.
        // When one matches, the filter that selects every test in all assemblies is written, as a test of the assembly may have the path of another one, such as a dynamic test whose class is in a referenced project.
        var assemblyDirectory = Path.GetFullPath(arguments.AssemblyDirectory);
        var sourceRoots = GetSourceRoots(rootDirectory);

        // The build output is read once, when a rule needs it, and then by the loader. A directory without projects is left to the loader, which fails.
        BuildOutputProjects? buildOutput = null;
        BuildOutputProjects GetBuildOutput() => buildOutput ??= BuildOutputReader.FindProjects(assemblyDirectory, sourceRoots);
        var impactAllMatch = impactAllRules.Length > 0 && Directory.Exists(assemblyDirectory) ? ImpactAllMatcher.Match(impactAllRules, changeSet, () => GetBuildOutput().Projects, ruleRootDirectory) : null;
        if (impactAllMatch != null && entryPointPlugin.GetFilterOfAll(null) is { } filterOfAll && GetBuildOutput().Projects.Count > 0)
        {
            var rootAssemblyName = GetBuildOutput().RootAssemblyName;
            if (arguments.ResultFilePath != null)
            {
                WriteResult(arguments.ResultFilePath, stream => ResultWriter.WriteImpactAll(stream, arguments, rootAssemblyName, filterOfAll, impactAllMatch));
            }

            if (arguments.ResponseFilePath != null && !WriteResponseFile(arguments.ResponseFilePath, entryPointPlugin.GetRunOptions(null, [])))
            {
                return Fail(NoResponseFile(entryPointPluginDescription));
            }

            Console.Out.WriteLine(filterOfAll);
            var testsOfAssembly = rootAssemblyName == null ? "tests" : $"tests of {rootAssemblyName}";
            Console.Error.WriteLine($"Impact analysis: all {testsOfAssembly} are impacted by the changes since {arguments.Since}, because {impactAllMatch.Describe()}.");
            return Succeeded;
        }

        if (!(await LoadAsync(assemblyDirectory, entryPointPlugin, sourceRoots, buildOutput, cancellationToken).ConfigureAwait(false)).TryGet(out var codeBase, out var loadError))
        {
            return Fail(loadError);
        }

        var result = await new ImpactAnalyzer(entryPointPlugin.EntryPointProvider).AnalyzeAsync(changeSet, codeBase.CodeBaseIndex, cancellationToken).ConfigureAwait(false);

        // The output directory of a test project has the assemblies of the projects it references too, whose entry points are not the ones that were built.
        // An entry point is kept by the assembly that runs it, since a test class can inherit its tests from a base class of a referenced project.
        var assemblyName = codeBase.RootAssemblyName;
        var entryPoints = result.EntryPoints.Where(x => assemblyName == null || x.Assembly == assemblyName).ToArray();
        var impactedEntryPoints = result.ImpactedEntryPoints.Where(x => assemblyName == null || x.EntryPoint.Assembly == assemblyName).ToArray();

        // A rule matched, but the runner has no filter that selects every entry point, so the filter of each one is written.
        IReadOnlyList<EntryPoint>? entryPointsToRun = impactAllMatch == null ? impactedEntryPoints.Select(x => x.EntryPoint).ToArray() : null;
        if (arguments.ResultFilePath != null)
        {
            WriteResult(arguments.ResultFilePath, stream => ResultWriter.Write(stream, arguments, assemblyName, entryPointPlugin, result, entryPoints, impactedEntryPoints, impactAllMatch));
        }

        RunOptions? runOptions = null;
        if (arguments.ResponseFilePath != null && !WriteResponseFile(arguments.ResponseFilePath, runOptions = entryPointPlugin.GetRunOptions(entryPointsToRun, entryPoints)))
        {
            return Fail(NoResponseFile(entryPointPluginDescription));
        }

        // A runner without a filter of all assemblies may have one of the assembly.
        var entryPointsOfAssembly = assemblyName == null ? "tests" : $"tests of {assemblyName}";
        var filters = entryPointsToRun == null && entryPointPlugin.GetFilterOfAll(assemblyName) is { } filterOfAssembly
            ? [filterOfAssembly]
            : OutputFilters.Get((entryPointsToRun ?? entryPoints).Select(entryPointPlugin.GetFilter), entryPointPlugin, assemblyName);
        foreach (var filter in filters)
        {
            Console.Out.WriteLine(filter);
        }

        if (impactAllMatch != null)
        {
            Console.Error.WriteLine($"Impact analysis: all {entryPoints.Length} {entryPointsOfAssembly} are impacted by the changes since {arguments.Since}, because {impactAllMatch.Describe()}.");
            return Succeeded;
        }

        Console.Error.WriteLine($"Impact analysis: {impactedEntryPoints.Length} of {entryPoints.Length} {entryPointsOfAssembly} are impacted by the changes since {arguments.Since}.");
        if (runOptions?.Note is { } note)
        {
            Console.Error.WriteLine($"Impact analysis: {note}");
        }

        // A source file that is not one of the projects belongs to a project that the analyzed one does not reference. What other files impact is not known.
        var otherFiles = result.UnanalyzedChanges.Select(x => x.Path).Where(x => !x.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (otherFiles.Length > 0)
        {
            var names = string.Join(", ", otherFiles.Take(MaximumFilesInMessage).Select(Path.GetFileName));
            var more = otherFiles.Length > MaximumFilesInMessage ? $" and {otherFiles.Length - MaximumFilesInMessage} more" : string.Empty;
            var subject = otherFiles.Length == 1 ? "1 changed file is not a C# source, so what it impacts" : $"{otherFiles.Length} changed files are not C# sources, so what they impact";
            Diagnostics.WriteWarning(WarningCode, $"{subject} is not known: {names}{more}.");
        }

        return Succeeded;
    }

    private static ImmutableArray<SourceRoot> GetSourceRoots(string? rootDirectory)
    {
        // A build that is to give the same assemblies wherever it runs writes the root of the repository as a fixed path. Paths that do not start with it are not touched.
        return rootDirectory == null ? ImmutableArray<SourceRoot>.Empty : [SourceRoot.ForRepository(rootDirectory)];
    }

    private static void WriteResult(string resultFilePath, Action<Stream> write)
    {
        var fullPath = Path.GetFullPath(resultFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        write(stream);
    }

    private static bool WriteResponseFile(string responseFilePath, RunOptions? runOptions)
    {
        if (runOptions == null)
        {
            return false;
        }

        // A response file has an argument on each line, and one with spaces, such as the identifier of a test with parameters, in quotes.
        var fullPath = Path.GetFullPath(responseFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllLines(fullPath, runOptions.Arguments.Select(x => x.Any(char.IsWhiteSpace) ? $"\"{x}\"" : x));
        return true;
    }

    private static string NoResponseFile(string entryPointPlugin)
    {
        return $"The runner of the entry points of the plugin {entryPointPlugin} has no response file, so {ResponseFileOption} cannot be used.";
    }

    private static void DeleteOutputFile(string? path)
    {
        if (path != null && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static async Task<R<AssemblyCodeBase, string>> LoadAsync(string assemblyDirectory, IEntryPointPlugin entryPointPlugin, ImmutableArray<SourceRoot> sourceRoots, BuildOutputProjects? buildOutput, CancellationToken cancellationToken)
    {
        // The projects, the one that was built and their project files are found from the assemblies and the dependencies file of the test project.
        var options = new AssemblyLoadOptions { SourceRoots = sourceRoots, BuildOutput = buildOutput };
        var loadResult = await AssemblyCodeBaseLoader.LoadAsync(assemblyDirectory, [entryPointPlugin.AssemblyEntryPointProvider], options, cancellationToken).ConfigureAwait(false);
        if (!loadResult.TryGet(out var codeBase, out var loadError))
        {
            return R.Error(loadError.Message);
        }

        foreach (var diagnostic in codeBase.Diagnostics)
        {
            // The format is the one a build recognizes as a warning, so that a build that runs the tool reports it as its own.
            Diagnostics.WriteWarning(WarningCode, diagnostic);
        }

        return R.Success(codeBase);
    }

    private static int Fail(string message)
    {
        // The format is the one a build recognizes as an error, so that a build that runs the tool reports it as its own.
        Diagnostics.WriteError(ErrorCode, message);
        return Failed;
    }
}
