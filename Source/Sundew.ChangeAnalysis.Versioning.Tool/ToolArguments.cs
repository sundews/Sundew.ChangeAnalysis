// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ToolArguments.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using Sundew.Base;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The arguments of the tool.
/// </summary>
/// <param name="PackagesPath">The packages that are compared: a .nupkg file, a folder of .nupkg files, or the folder of an extracted package.</param>
/// <param name="BaselinePath">The packages that consumers have, in the same forms.</param>
/// <param name="Check">Whether the tool fails when the version of a package is too low for its changes.</param>
/// <param name="VersionsBelowOne">What a version below 1.0 needs.</param>
/// <param name="ResultFilePath">The path of the file the result is written to, or <c>null</c> to write no file.</param>
internal sealed record ToolArguments(string PackagesPath, string BaselinePath, bool Check, VersionsBelowOne VersionsBelowOne, string? ResultFilePath)
{
    /// <summary>
    /// The description of the arguments.
    /// </summary>
    public const string Usage = """
        Usage: sva --packages <path> --baseline <path> [options]

        Tells whether the changes from the baseline to the packages are major, minor or patch changes, and writes that level on its own to the standard output.
        Packages are paired by id. For each framework, the public API of the assemblies that code compiles against is compared, and then the frameworks, the
        dependencies, the other files and the metadata. Dependencies are looked for among the packages on the same side and in the global packages folder.
        What a package has besides its API, such as the command line of a tool, is not compared.

          --packages <path>         The packages to compare: a .nupkg file, a folder of .nupkg files, or the folder of an extracted package.
          --baseline <path>         The packages that consumers have, usually the last release, in the same forms.
          --check                   Fails when the version of a package is too low for its changes. Against its baseline, a higher major version declares
                                    a major change, a higher minor version a minor one, and a higher patch version a patch change.
          --below-one <mode>        What a version below 1.0 needs. shifted, the default: one level less, so that a major change needs a new minor version.
                                    strict: the same as from 1.0.
          --result <file>           Also writes the result to this file as JSON: the level, the findings and the check of each package.

        Exit code: 0 when the comparison ran, 1 when it could not run, and 2 when --check found a version that is too low.
        """;

    private const string PackagesOption = "--packages";
    private const string BaselineOption = "--baseline";
    private const string CheckOption = "--check";
    private const string BelowOneOption = "--below-one";
    private const string ResultOption = "--result";

    /// <summary>
    /// Parses the specified command line arguments.
    /// </summary>
    /// <param name="arguments">The command line arguments.</param>
    /// <returns>The arguments of the tool, or what is wrong with the command line.</returns>
    public static R<ToolArguments, string> Parse(IReadOnlyList<string> arguments)
    {
        string? packagesPath = null;
        string? baselinePath = null;
        var check = false;
        var versionsBelowOne = VersionsBelowOne.Shifted;
        string? resultFilePath = null;
        for (var index = 0; index < arguments.Count; index++)
        {
            var option = arguments[index];
            if (option == CheckOption)
            {
                check = true;
                continue;
            }

            if (option is not (PackagesOption or BaselineOption or BelowOneOption or ResultOption))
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
                case BaselineOption:
                    baselinePath = value;
                    break;
                case BelowOneOption:
                    if (!Enum.TryParse(value, true, out versionsBelowOne) || int.TryParse(value, out _))
                    {
                        return R.Error($"The value '{value}' of '{BelowOneOption}' is neither shifted nor strict.");
                    }

                    break;
                default:
                    resultFilePath = value;
                    break;
            }
        }

        if (packagesPath == null || baselinePath == null)
        {
            return R.Error($"The option '{(packagesPath == null ? PackagesOption : BaselineOption)}' is required.");
        }

        return R.Success(new ToolArguments(packagesPath, baselinePath, check, versionsBelowOne, resultFilePath));
    }
}
