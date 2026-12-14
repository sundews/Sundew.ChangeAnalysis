// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolArguments.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Sundew.Base;
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.ToolHost;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The arguments of the tool.
/// </summary>
/// <param name="PackagesPath">The packages that are compared: a .nupkg file, a folder of .nupkg files, or the folder of an extracted package; or <c>null</c> to predict the bump from the projects, see <see cref="ProjectsPath"/>.</param>
/// <param name="BaselinePath">The packages that consumers have, in the same forms, or <c>null</c> to get the packages of the version of the base of the changes.</param>
/// <param name="Since">What the changes of the sources are relative to, as it was given, or <c>null</c> when it was not given.</param>
/// <param name="RepositoryPath">A path inside the repository that the packages were built from.</param>
/// <param name="PluginPaths">The paths of the plugin assemblies and of the directories whose assemblies are plugins.</param>
/// <param name="VersionsBelowOne">What a version below 1.0 needs.</param>
/// <param name="ResultFilePath">The path of the file the result is written to, or <c>null</c> to write no file.</param>
/// <param name="Base">What the packages are compared with when no baseline is given, or <c>null</c> for the packages of the release when the base of the changes has a version in its name, and its sources otherwise.</param>
/// <param name="ProjectsPath">The projects of the repository that MSBuild evaluates: a solution (.slnx or .sln), a project file, or a folder; or <c>null</c> when they are not evaluated.
/// Without <see cref="PackagesPath"/>, the bump is predicted from them before the build; with it, they tell which packages were removed.</param>
internal sealed record ToolArguments(
    string? PackagesPath,
    string? BaselinePath,
    string? Since,
    string RepositoryPath,
    ImmutableArray<string> PluginPaths,
    VersionsBelowOne VersionsBelowOne,
    string? ResultFilePath,
    BaseKind? Base = null,
    string? ProjectsPath = null)
{
    /// <summary>
    /// The description of the arguments.
    /// </summary>
    public const string Usage = """
        Usage: sva --packages <path> [options]
               sva --projects <path> [options]

        Tells whether the changes since the last release are major, minor or patch changes, and writes the bump of the version that they need on its own
        to the standard output: major, minor, patch, or none when nothing that is shipped changed.
        The packages of the build are compared with those of the release, paired by id: for each framework the public API of the assemblies that code
        compiles against, and then the frameworks, the dependencies, the other files and the metadata. The changes of the sources since the release tell
        what changed without changing the API, through the debug information of the packages (a .snupkg beside each .nupkg, or embedded): a changed
        declaration is a patch change, and a change of comments or formatting, or of files that no package ships, is none.
        What a package has besides its API, such as the command line of a tool, is not compared.
        With --projects and without --packages, the bump is predicted before the build: MSBuild evaluates the projects as they are and as they were at the
        base of --since, without restoring or building them, and what they would pack is compared, without the public API, which the build tells.
        A package that was packed at the base and is not anymore was removed, which is a major change (MA51).

          --packages <path>             The packages to compare: a .nupkg file, a folder of .nupkg files, or the folder of an extracted package.
          --projects <path>             The projects of the repository: a solution (.slnx or .sln), a project file (.csproj, .fsproj or .vbproj), or a
                                        folder, whose project files below it are taken, except in bin, obj and hidden folders. Without --packages, the
                                        bump is predicted from them: a project that is packed is compared with the one at the base of --since, copied
                                        from the repository into a temporary folder; a <Version> that was changed since and is a bump from the
                                        version of the release raises the bump to at least that bump.
                                        With --packages, the packages are compared, and a package that the base packed and no project packs now was
                                        removed (MA51). At least one of --packages and --projects is required.
          --since [<source>#]<value>    What the changes are relative to, for the change source named before the #. Default: tag:v.*, the last release.
                                        git, the default source, takes tag:<pattern>, the latest tag that matches on the history of the checked out
                                        commit and is not a prerelease; commit:<revision>, that commit; or a revision, where its history and that of the
                                        checked out commit part. The version in the name of a tag, such as 17.0.0 in v.17.0.0, is that of the release.
          --repository <path>           A path inside the repository that the packages were built from. Default: the current directory.
          --baseline <path>             The packages that consumers have, in the same forms as --packages. Default: the packages of the version of the
                                        tag, from the global packages folder or the NuGet sources of the repository. Without --since, only the packages
                                        are compared, and git plays no part.
          --base <kind>                 What the packages are compared with when --baseline is not given. release: the packages of the version in the
                                        name of the base. sources: the sources as they were at the base, compiled again from what the debug information
                                        of the build records, for a pull request or a repository without a release; the frameworks, dependencies and
                                        files of the packages are then not compared. Default: release when the base has a version, sources otherwise.
          --plugins <paths>             Plugin assemblies, or directories whose assemblies are read, separated by ';'. Can be given more than once.
                                        Nothing else is loaded as a plugin. git is part of the tool.
          --below-one <mode>            What a version below 1.0 needs, by the version of the package. shifted, the default: one level less, so that a
                                        major change needs a minor bump. strict: the same as from 1.0.
          --result <file>               Also writes the result to this file as JSON: the bump, and the level and the findings of each package with their
                                        files and lines.

        Exit code: 0 when the comparison ran, and 1 when it could not run.
        """;

    /// <summary>
    /// What the changes are relative to when <c>--since</c> is not given: the last release, tagged as <c>v.</c> and its version.
    /// </summary>
    public const string DefaultSince = GitChangeSourcePlugin.TagPrefix + "v.*";

    private const string PackagesOption = "--packages";
    private const string BaselineOption = "--baseline";
    private const string SinceOption = "--since";
    private const string RepositoryOption = "--repository";
    private const string PluginsOption = "--plugins";
    private const string BelowOneOption = "--below-one";
    private const string ResultOption = "--result";
    private const string BaseOption = "--base";
    private const string ProjectsOption = "--projects";
    private const char PathSeparator = ';';

    /// <summary>
    /// Gets a value indicating whether the changes of the sources are compared too, which they are unless the baseline was given without <c>--since</c>.
    /// </summary>
    public bool ComparesSources => this.Since != null || this.BaselinePath == null;

    /// <summary>
    /// Gets a value indicating whether the bump is predicted from the projects, before the build: the projects are given without the packages.
    /// </summary>
    public bool IsPrediction => this.PackagesPath == null && this.ProjectsPath != null;

    /// <summary>
    /// Gets the scheme of the change source and what the change source is given.
    /// </summary>
    public (string Scheme, string Value) ChangeSource => ChangeSourceArgument.Split(this.Since ?? DefaultSince, GitChangeSourcePlugin.PluginScheme);

    /// <summary>
    /// Parses the specified command line arguments.
    /// </summary>
    /// <param name="arguments">The command line arguments.</param>
    /// <returns>The arguments of the tool, or what is wrong with the command line.</returns>
    public static R<ToolArguments, string> Parse(IReadOnlyList<string> arguments)
    {
        string? packagesPath = null;
        string? baselinePath = null;
        string? since = null;
        string? repositoryPath = null;
        var pluginPaths = ImmutableArray.CreateBuilder<string>();
        var versionsBelowOne = VersionsBelowOne.Shifted;
        string? resultFilePath = null;
        BaseKind? baseKind = null;
        string? projectsPath = null;
        for (var index = 0; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (option is not (PackagesOption or BaselineOption or SinceOption or RepositoryOption or PluginsOption or BelowOneOption or ResultOption or BaseOption or ProjectsOption))
            {
                return R.Error($"The option '{option}' is not known.");
            }

            if (index + 1 >= arguments.Count)
            {
                return R.Error($"The option '{option}' has no value.");
            }

            var value = arguments[++index];
            switch (option)
            {
                case PackagesOption:
                    packagesPath = value;
                    break;
                case ProjectsOption:
                    projectsPath = value;
                    break;
                case BaselineOption:
                    baselinePath = value;
                    break;
                case SinceOption:
                    since = value;
                    break;
                case RepositoryOption:
                    repositoryPath = value;
                    break;
                case PluginsOption:
                    pluginPaths.AddRange(value.Split(PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                case BelowOneOption:
                    if (!Enum.TryParse(value, true, out versionsBelowOne) || int.TryParse(value, out _))
                    {
                        return R.Error($"The value '{value}' of '{BelowOneOption}' is neither shifted nor strict.");
                    }

                    break;
                case BaseOption:
                    if (!Enum.TryParse<BaseKind>(value, true, out var parsedBaseKind) || int.TryParse(value, out _))
                    {
                        return R.Error($"The value '{value}' of '{BaseOption}' is neither release nor sources.");
                    }

                    baseKind = parsedBaseKind;
                    break;
                default:
                    resultFilePath = value;
                    break;
            }
        }

        if (packagesPath == null && projectsPath == null)
        {
            return R.Error($"At least one of the options '{PackagesOption}' and '{ProjectsOption}' is required.");
        }

        if (packagesPath == null && (baselinePath != null || baseKind != null))
        {
            return R.Error($"The option '{(baselinePath != null ? BaselineOption : BaseOption)}' cannot be given with '{ProjectsOption}' without '{PackagesOption}': the projects are compared with the projects at the base of '{SinceOption}'.");
        }

        if (baseKind != null && baselinePath != null)
        {
            return R.Error($"The options '{BaseOption}' and '{BaselineOption}' cannot be given together: a baseline is what the packages are compared with.");
        }

        return R.Success(new ToolArguments(packagesPath, baselinePath, since, repositoryPath ?? Environment.CurrentDirectory, pluginPaths.ToImmutable(), versionsBelowOne, resultFilePath, baseKind, projectsPath));
    }
}
