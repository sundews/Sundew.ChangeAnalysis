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

/// <summary>
/// The arguments of the tool.
/// </summary>
/// <param name="AssemblyDirectory">The directory that contains the assemblies of the projects and their debug information: the output directory of a test project.</param>
/// <param name="RepositoryPath">A path inside the repository.</param>
/// <param name="Since">What the changes are relative to, as it was given: the scheme of the change source, a <c>#</c> and its value, or a git revision on its own.</param>
/// <param name="EntryPoints">The name of the entry point plugin, or <c>null</c> to use the one that applies to the assemblies.</param>
/// <param name="PluginPaths">The paths of the plugin assemblies and of the directories whose assemblies are plugins.</param>
/// <param name="ResultFilePath">The path of the file the result is written to, or <c>null</c> to write no file.</param>
internal sealed record ToolArguments(
    string AssemblyDirectory,
    string RepositoryPath,
    string Since,
    string? EntryPoints,
    ImmutableArray<string> PluginPaths,
    string? ResultFilePath)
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
                                        tag:v*, the latest tag that matches on the history of the checked out commit.
          --entry-points <name>         The plugin that finds the tests, such as tunit. Default: the one whose framework is among the assemblies.
          --plugins <paths>             Plugin assemblies, or directories whose assemblies are read, separated by ';'. Can be given more than once.
                                        Nothing else is loaded as a plugin. git and tunit are part of the tool.
          --result <file>               Also writes the result to this file as JSON: why each test is impacted, the changed declarations and the filters to run the tests.
        """;

    /// <summary>
    /// The separator of a scheme and its value in <c>--since</c>.
    /// </summary>
    public const char SchemeSeparator = '#';

    private const string AssembliesOption = "--assemblies";
    private const string RepositoryOption = "--repository";
    private const string SinceOption = "--since";
    private const string EntryPointsOption = "--entry-points";
    private const string PluginsOption = "--plugins";
    private const string ResultOption = "--result";
    private const char PathSeparator = ';';

    /// <summary>
    /// Gets the scheme of the change source and what the change source is given.
    /// </summary>
    public (string Scheme, string Value) ChangeSource
    {
        get
        {
            // A revision on its own is a git revision. A git revision that contains a # needs the scheme: git#feature#1.
            var separatorIndex = this.Since.IndexOf(SchemeSeparator);
            return separatorIndex < 0 ? (GitChangeSourcePlugin.PluginScheme, this.Since) : (this.Since[..separatorIndex], this.Since[(separatorIndex + 1)..]);
        }
    }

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
        for (var index = 0; index < arguments.Count; index += 2)
        {
            var option = arguments[index];
            if (index + 1 >= arguments.Count)
            {
                return R.Error($"The option '{option}' has no value.");
            }

            var value = arguments[index + 1];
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
                default:
                    return R.Error($"The option '{option}' is not known.");
            }
        }

        if (assemblyDirectory == null)
        {
            return R.Error($"The option '{AssembliesOption}' is required.");
        }

        return R.Success(new ToolArguments(assemblyDirectory, repositoryPath ?? Environment.CurrentDirectory, since ?? GitCommitRange.Head, entryPoints, pluginPaths.ToImmutable(), resultFilePath));
    }
}
