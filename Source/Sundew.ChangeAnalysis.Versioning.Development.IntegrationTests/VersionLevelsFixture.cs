// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersionLevelsFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using AwesomeAssertions;
using NuGet.Versioning;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Tests the levels that versions declare and need.
/// </summary>
public class VersionLevelsFixture
{
    [Test]
    [Arguments("17.0.0", "18.0.0", ChangeLevel.Major)]
    [Arguments("17.0.0", "17.1.0", ChangeLevel.Minor)]
    [Arguments("17.0.0", "17.0.1", ChangeLevel.Patch)]
    [Arguments("17.0.0", "17.0.0", ChangeLevel.None)]
    [Arguments("17.2.0", "17.1.5", ChangeLevel.None)]
    [Arguments("17.0.0", "16.9.0", ChangeLevel.None)]
    [Arguments("17.0.0", "18.0.0-u20261129-120000-ci", ChangeLevel.Major)]
    [Arguments("17.0.3", "17.1.0", ChangeLevel.Minor)]
    public void GetDeclaredLevel_When_VersionIsCompared_Then_LevelShouldFollowFromTheFirstNumberThatDiffers(string baseVersion, string version, ChangeLevel expectedLevel)
    {
        VersionLevels.GetDeclaredLevel(NuGetVersion.Parse(baseVersion), NuGetVersion.Parse(version)).Should().Be(expectedLevel);
    }

    [Test]
    [Arguments(ChangeLevel.Major, "0.2.0", VersionsBelowOne.Shifted, ChangeLevel.Minor)]
    [Arguments(ChangeLevel.Minor, "0.2.0", VersionsBelowOne.Shifted, ChangeLevel.Patch)]
    [Arguments(ChangeLevel.Patch, "0.2.0", VersionsBelowOne.Shifted, ChangeLevel.Patch)]
    [Arguments(ChangeLevel.None, "0.2.0", VersionsBelowOne.Shifted, ChangeLevel.None)]
    [Arguments(ChangeLevel.Major, "0.2.0", VersionsBelowOne.Strict, ChangeLevel.Major)]
    [Arguments(ChangeLevel.Major, "1.0.0", VersionsBelowOne.Shifted, ChangeLevel.Major)]
    [Arguments(ChangeLevel.Minor, "2.3.0", VersionsBelowOne.Shifted, ChangeLevel.Minor)]
    public void GetRequiredLevel_When_LevelIsGiven_Then_VersionBelowOneShouldNeedOneLevelLessUnlessStrict(ChangeLevel level, string version, VersionsBelowOne versionsBelowOne, ChangeLevel expectedLevel)
    {
        VersionLevels.GetRequiredLevel(level, NuGetVersion.Parse(version), versionsBelowOne).Should().Be(expectedLevel);
    }
}
