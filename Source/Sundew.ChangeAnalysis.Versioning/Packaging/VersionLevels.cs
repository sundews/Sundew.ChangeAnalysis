// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersionLevels.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Versioning;

/// <summary>
/// Relates versions to levels: the level that a version declares against its base, and the level that changes need for a version.
/// </summary>
public static class VersionLevels
{
    /// <summary>
    /// Gets the level that a version declares against the version of its base: a higher major version declares a major change, a higher minor version a minor one,
    /// and a higher patch version a patch change. A version that is not higher declares none. What comes after the patch version, such as a prerelease label, plays no part.
    /// </summary>
    /// <param name="baseVersion">The version of the base.</param>
    /// <param name="version">The version.</param>
    /// <returns>The level.</returns>
    public static ChangeLevel GetDeclaredLevel(NuGetVersion baseVersion, NuGetVersion version)
    {
        if (version.Major != baseVersion.Major)
        {
            return version.Major > baseVersion.Major ? ChangeLevel.Major : ChangeLevel.None;
        }

        if (version.Minor != baseVersion.Minor)
        {
            return version.Minor > baseVersion.Minor ? ChangeLevel.Minor : ChangeLevel.None;
        }

        return version.Patch > baseVersion.Patch ? ChangeLevel.Patch : ChangeLevel.None;
    }

    /// <summary>
    /// Gets the level that a version must declare for changes of a level.
    /// </summary>
    /// <param name="level">The level of the changes.</param>
    /// <param name="version">The version.</param>
    /// <param name="versionsBelowOne">How a version below 1.0 is treated.</param>
    /// <returns>The level that is needed.</returns>
    public static ChangeLevel GetRequiredLevel(ChangeLevel level, NuGetVersion version, VersionsBelowOne versionsBelowOne = VersionsBelowOne.Shifted)
    {
        if (version.Major > 0 || versionsBelowOne == VersionsBelowOne.Strict)
        {
            return level;
        }

        return level switch
        {
            ChangeLevel.Major => ChangeLevel.Minor,
            ChangeLevel.Minor => ChangeLevel.Patch,
            _ => level,
        };
    }
}
