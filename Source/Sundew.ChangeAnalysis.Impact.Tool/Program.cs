// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.Impact.Cecil;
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
        // The plugins are chosen before anything is loaded, so that a wrong option fails at once.
        if (!PluginCatalog.Create([typeof(GitChangeSourcePlugin).Assembly, typeof(TUnitEntryPointPlugin).Assembly], [PluginKind.ChangeSource, EntryPointPlugins.Kind], arguments.PluginPaths).TryGet(out var catalog, out var catalogError))
        {
            return Fail(catalogError);
        }

        if (!catalog.GetEntryPoints(arguments.EntryPoints, Path.GetFullPath(arguments.AssemblyDirectory)).TryGet(out var entryPointPlugin, out var entryPointError))
        {
            return Fail(entryPointError);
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
        if (!(await LoadAsync(arguments.AssemblyDirectory, entryPointPlugin, rootDirectory, cancellationToken).ConfigureAwait(false)).TryGet(out var codeBase, out var loadError))
        {
            return Fail(loadError);
        }

        // The result file of an earlier run is not a change of the code, wherever it was written.
        string[] excludedPaths = arguments.ResultFilePath != null ? [arguments.ResultFilePath] : [];
        var changesResult = await new ExcludingChangeSource(changeSource, excludedPaths).GetChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!changesResult.TryGet(out var changeSet, out var changeSourceError))
        {
            return Fail(changeSourceError.Message);
        }

        var result = await new ImpactAnalyzer(entryPointPlugin.EntryPointProvider).AnalyzeAsync(changeSet, codeBase.CodeBaseIndex, cancellationToken).ConfigureAwait(false);
        var impactAllMatch = ImpactAllMatcher.Match(impactAllRules, changeSet, result, codeBase.CodeBaseIndex, ruleRootDirectory);

        // The output directory of a test project has the assemblies of the projects it references too, whose entry points are not the ones that were built.
        var assemblyName = codeBase.RootAssemblyName;
        var entryPoints = result.EntryPoints.Where(x => assemblyName == null || x.Symbol.Assembly == assemblyName).ToArray();
        var impactedEntryPoints = result.ImpactedEntryPoints.Where(x => assemblyName == null || x.EntryPoint.Symbol.Assembly == assemblyName).ToArray();
        if (arguments.ResultFilePath != null)
        {
            var resultFilePath = Path.GetFullPath(arguments.ResultFilePath);
            Directory.CreateDirectory(Path.GetDirectoryName(resultFilePath)!);
            await using var stream = new FileStream(resultFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            ResultWriter.Write(stream, arguments, assemblyName, entryPointPlugin, result, entryPoints, impactedEntryPoints, impactAllMatch);
        }

        var entryPointsOfAssembly = assemblyName == null ? "tests" : $"tests of {assemblyName}";
        if (impactAllMatch != null)
        {
            // Every test is impacted, and the plugin selects them all with one filter when its runner has one.
            var filters = entryPointPlugin.GetFilterOfAll(assemblyName) is { } filterOfAll ? [filterOfAll] : entryPoints.Select(entryPointPlugin.GetFilter).ToArray();
            foreach (var filter in filters)
            {
                Console.Out.WriteLine(filter);
            }

            Console.Error.WriteLine($"Impact analysis: all {entryPoints.Length} {entryPointsOfAssembly} are impacted by the changes since {arguments.Since}, because {impactAllMatch.Describe()}.");
            return Succeeded;
        }

        foreach (var impactedEntryPoint in impactedEntryPoints)
        {
            Console.Out.WriteLine(entryPointPlugin.GetFilter(impactedEntryPoint.EntryPoint));
        }

        Console.Error.WriteLine($"Impact analysis: {impactedEntryPoints.Length} of {entryPoints.Length} {entryPointsOfAssembly} are impacted by the changes since {arguments.Since}.");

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

    private static async Task<R<AssemblyCodeBase, string>> LoadAsync(string assemblyDirectory, IEntryPointPlugin entryPointPlugin, string? rootDirectory, CancellationToken cancellationToken)
    {
        // The projects, the one that was built and their project files are found from the assemblies and the dependencies file of the test project.
        // A build that is to give the same assemblies wherever it runs writes the root of the repository as a fixed path. Paths that do not start with it are not touched.
        var options = new AssemblyLoadOptions { SourceRoots = rootDirectory == null ? ImmutableArray<SourceRoot>.Empty : [SourceRoot.ForRepository(rootDirectory)] };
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
