// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolArguments.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Sundew.Base;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// The arguments of the tool.
/// </summary>
/// <param name="AssemblyDirectory">The directory that contains the assemblies of the projects and their debug information: the output directory of a test project.</param>
/// <param name="RepositoryPath">A path inside the repository.</param>
/// <param name="Since">What the changes are relative to, as it was given: the scheme of the change source, a <c>#</c> and its value, or a git revision on its own.</param>
/// <param name="EntryPoints">The name of the entry point plugin, a <c>#</c> and what the plugin is given, or <c>null</c> to use the one that applies to the assemblies.</param>
/// <param name="PluginPaths">The paths of the plugin assemblies and of the directories whose assemblies are plugins.</param>
/// <param name="ResultFilePath">The path of the file the result is written to, or <c>null</c> to write no file.</param>
/// <param name="ImpactAllRules">The rules given with <c>--impact-all</c>, which make every test impacted when a change matches one.</param>
/// <param name="ReadsConfiguration">Whether the rules of the <c>.sia.json</c> file of the repository are read too, which <c>--no-config</c> turns off.</param>
/// <param name="ResponseFilePath">The path of the response file that the options of the run of the impacted tests are written to, or <c>null</c> to write no file.</param>
internal sealed record ToolArguments(
    string AssemblyDirectory,
    string RepositoryPath,
    string Since,
    string? EntryPoints,
    ImmutableArray<string> PluginPaths,
    string? ResultFilePath,
    ImmutableArray<ImpactAllRule> ImpactAllRules = default,
    bool ReadsConfiguration = true,
    string? ResponseFilePath = null)
{
    /// <summary>
    /// The description of the arguments.
    /// </summary>
    public const string Usage = """
        Usage: sia --assemblies <directory> [options]

        Lists the tests that are impacted by the changes since a commit, one on each line, as the filter that selects the test when it is run.

          --assemblies <directory>      The output directory of a test project after it was built: its assemblies and their debug information.
          --repository <path>           A path inside the repository. Default: the current directory.
          --since [<source>#]<value>    What the changes are relative to, for the change source named before the #. Default: HEAD.
                                        git, the default source, takes a commit, a branch or a tag. The changes are those between the commit where its
                                        history and that of the checked out commit part, and the files that were built, committed or not.
                                        HEAD gives what is not committed. commit:<revision> is that commit itself, and tag:<pattern>, such as
                                        tag:v*, the latest tag that matches on the history of the checked out commit and is not a prerelease.
          --entry-points <name>[#<value>]
                                        The plugin that finds the tests, such as tunit, and what it is given after the #. Default: the one whose
                                        framework is among the assemblies. tunit#<file> takes the tests that the test application discovered, written
                                        with its option --list-tests json, so that the response file selects exactly the impacted tests.
          --plugins <paths>             Plugin assemblies, or directories whose assemblies are read, separated by ';'. Can be given more than once.
                                        Nothing else is loaded as a plugin. git and tunit are part of the tool.
          --result <file>               Also writes the result to this file as JSON: why each test is impacted, the changed declarations and the filters to run the tests.
          --response-file <file>        Also writes the options that run the impacted tests in one run to this file, one on each line, such as
                                        dotnet exec Tests.dll @<file>. When no test is impacted, the run selects none and succeeds.
          --impact-all <rule>           Every test is impacted when a change matches the rule, and the output is the filter that selects them all. Can be given
                                        more than once, besides the rules of the .sia.json file at the root of the repository.
                                        path:<glob>                 a changed file, relative to the root, such as path:Source/Directory.Build.props or
                                                                    path:eng/**; ** stands for any directories and * for any characters but /.
                                        project:<name or path>      a changed file of the project, named by its assembly or project file, such as
                                                                    project:Shop or project:Shop.csproj, or by the path of its project file.
                                                                    * and ? match many, such as project:Shop.* or project:src/**/*.csproj.
                                        namespace:<name>            a changed declaration in the namespace or below it; * stands for any characters.
                                        unanalyzed                  a changed file that is not a C# source, whose impact is not known.
          --no-config                   The rules of the .sia.json file are not read.
        """;

    /// <summary>
    /// The separator of a scheme and its value in <c>--since</c>.
    /// </summary>
    public const char SchemeSeparator = ChangeSourceArgument.SchemeSeparator;

    /// <summary>
    /// The option that chooses the entry point plugin and its value.
    /// </summary>
    public const string EntryPointsOption = "--entry-points";

    private const string AssembliesOption = "--assemblies";
    private const string RepositoryOption = "--repository";
    private const string SinceOption = "--since";
    private const string PluginsOption = "--plugins";
    private const string ResultOption = "--result";
    private const string ResponseFileOption = "--response-file";
    private const string ImpactAllOption = "--impact-all";
    private const string NoConfigOption = "--no-config";
    private const char PathSeparator = ';';

    /// <summary>
    /// Gets the scheme of the change source and what the change source is given.
    /// </summary>
    public (string Scheme, string Value) ChangeSource => ChangeSourceArgument.Split(this.Since, GitChangeSourcePlugin.PluginScheme);

    /// <summary>
    /// Gets the name of the entry point plugin, or <c>null</c> to use the one that applies to the assemblies, and what the plugin is given, or <c>null</c> when nothing follows a <c>#</c>.
    /// </summary>
    public (string? Name, string? Value) EntryPointPlugin => this.EntryPoints?.IndexOf(SchemeSeparator) is { } separatorIndex and >= 0
        ? (separatorIndex == 0 ? null : this.EntryPoints[..separatorIndex], separatorIndex + 1 == this.EntryPoints.Length ? null : this.EntryPoints[(separatorIndex + 1)..])
        : (this.EntryPoints, null);

    /// <summary>
    /// Parses the specified command line arguments.
    /// </summary>
    /// <param name="arguments">The command line arguments.</param>
    /// <returns>The arguments of the tool, or what is wrong with the command line.</returns>
    public static R<ToolArguments, string> Parse(IReadOnlyList<string> arguments)
    {
        string? assemblyDirectory = null;
        string? repositoryPath = null;
        string? since = null;
        string? entryPoints = null;
        var pluginPaths = ImmutableArray.CreateBuilder<string>();
        string? resultFilePath = null;
        string? responseFilePath = null;
        var impactAllRules = ImmutableArray.CreateBuilder<ImpactAllRule>();
        var readsConfiguration = true;
        for (var index = 0; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (option == NoConfigOption)
            {
                readsConfiguration = false;
                continue;
            }

            if (index + 1 >= arguments.Count)
            {
                return R.Error($"The option '{option}' has no value.");
            }

            var value = arguments[++index];
            switch (option)
            {
                case AssembliesOption:
                    assemblyDirectory = value;
                    break;
                case RepositoryOption:
                    repositoryPath = value;
                    break;
                case SinceOption:
                    since = value;
                    break;
                case EntryPointsOption:
                    entryPoints = value;
                    break;
                case PluginsOption:
                    pluginPaths.AddRange(value.Split(PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                case ResultOption:
                    resultFilePath = value;
                    break;
                case ResponseFileOption:
                    responseFilePath = value;
                    break;
                case ImpactAllOption:
                    if (!ImpactAllRule.Parse(value, ImpactAllOption).TryGet(out var rule, out var ruleError))
                    {
                        return R.Error(ruleError);
                    }

                    impactAllRules.Add(rule);
                    break;
                default:
                    return R.Error($"The option '{option}' is not known.");
            }
        }

        if (assemblyDirectory == null)
        {
            return R.Error($"The option '{AssembliesOption}' is required.");
        }

        return R.Success(new ToolArguments(assemblyDirectory, repositoryPath ?? Environment.CurrentDirectory, since ?? GitCommitRange.Head, entryPoints, pluginPaths.ToImmutable(), resultFilePath, impactAllRules.ToImmutable(), readsConfiguration, responseFilePath));
    }
}
