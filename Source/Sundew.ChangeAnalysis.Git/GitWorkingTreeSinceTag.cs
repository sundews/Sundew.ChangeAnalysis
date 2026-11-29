// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitWorkingTreeSinceTag.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using System.Text.RegularExpressions;

/// <summary>
/// Selects the changes of the working tree since a tag that is found by its name, such as the tag of the last release:
/// what differs between the files on disk and the latest tag that matches a pattern and is on the history of the commit that is checked out.
/// The latest tag is the one whose name is the highest version, the way <c>git tag --sort=version:refname</c> orders the tags, and not the one that was created last.
/// A prerelease comes before its release, so <c>v.2.0.0-beta.1</c> is lower than <c>v.2.0.0</c>. The base of the changes says which tag that is.
/// </summary>
/// <param name="TagPattern">The pattern that the name of the tag matches, the way <c>git tag --list</c> matches it: <c>*</c> stands for any characters,
/// so <c>v*</c> matches <c>v1.2.0</c> and <c>v.17.0.0</c>.</param>
/// <param name="IncludeUntracked">A value indicating whether files that git does not track and does not ignore are included as added files.</param>
/// <param name="SkipPrereleases">A value indicating whether the tags of prereleases are passed over, so that the base is the last release, see <see cref="IsPrerelease"/>.</param>
public sealed partial record GitWorkingTreeSinceTag(string TagPattern, bool IncludeUntracked = true, bool SkipPrereleases = true)
{
    /// <summary>
    /// Gets a value indicating whether the specified name of a tag is that of a prerelease: a version of at least two numbers is followed by a <c>-</c>,
    /// as in <c>v.2.0.0-beta.1</c>. What follows a <c>+</c> is build metadata and plays no part, and a date such as <c>release-2024-05-01</c> is no version.
    /// </summary>
    /// <param name="tagName">The name of the tag.</param>
    /// <returns><c>true</c> when the tag is that of a prerelease.</returns>
    public static bool IsPrerelease(string tagName)
    {
        var plus = tagName.IndexOf('+');
        return PrereleaseVersion().IsMatch(plus < 0 ? tagName : tagName[..plus]);
    }

    [GeneratedRegex(@"(?<![0-9])[0-9]+(\.[0-9]+)+-", RegexOptions.CultureInvariant)]
    private static partial Regex PrereleaseVersion();
}
