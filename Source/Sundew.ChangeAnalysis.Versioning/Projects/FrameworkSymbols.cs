// --------------------------------------------------------------------------------------------------------------------
// <copyright file="FrameworkSymbols.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Generic;
using System.Linq;
using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The preprocessor symbols that the .NET SDK defines for a target framework in its targets, which an evaluation of a project does not run: such as <c>NET</c>, <c>NET8_0</c> and <c>NET8_0_OR_GREATER</c>,
/// <c>NETSTANDARD2_0</c>, or <c>NETFRAMEWORK</c> and <c>NET472</c>, and those of the platform of a framework such as <c>net8.0-windows</c>: <c>WINDOWS</c>, <c>WINDOWS7_0</c> and <c>WINDOWS7_0_OR_GREATER</c>.
/// </summary>
public static class FrameworkSymbols
{
    private const string OrGreaterSuffix = "_OR_GREATER";
    private static readonly Version[] NetCoreVersions = [new(1, 0), new(1, 1), new(2, 0), new(2, 1), new(2, 2), new(3, 0), new(3, 1)];
    private static readonly Version[] NetStandardVersions = [new(1, 0), new(1, 1), new(1, 2), new(1, 3), new(1, 4), new(1, 5), new(1, 6), new(2, 0), new(2, 1)];
    private static readonly Version[] NetFrameworkVersions =
    [
        new(2, 0), new(3, 0), new(3, 5), new(4, 0), new(4, 5), new(4, 5, 1), new(4, 5, 2), new(4, 6), new(4, 6, 1), new(4, 6, 2), new(4, 7), new(4, 7, 1), new(4, 7, 2), new(4, 8), new(4, 8, 1),
    ];

    /// <summary>
    /// Gets the symbols that the SDK defines for a framework.
    /// </summary>
    /// <param name="framework">The framework.</param>
    /// <param name="platformVersion">The version of the platform of the framework as MSBuild evaluated it (<c>EffectiveTargetPlatformVersion</c>), such as <c>7.0</c>, the default for <c>net8.0-windows</c>,
    /// or <c>null</c> for the version that the framework names, if any.</param>
    /// <param name="supportedPlatformVersions">The versions of the platform that the SDK supports (the <c>SdkSupportedTargetPlatformVersion</c> items, normalized as the SDK normalizes them),
    /// for which those up to the version of the framework are defined with <c>_OR_GREATER</c>, or <c>null</c> for the version of the framework only.</param>
    /// <returns>The symbols, none for a framework that the SDK defines none for.</returns>
    public static ValueArray<string> Get(NuGetFramework framework, string? platformVersion = null, IEnumerable<string>? supportedPlatformVersions = null)
    {
        var symbols = new List<string>();
        var version = framework.Version;
        switch (framework.Framework)
        {
            case FrameworkConstants.FrameworkIdentifiers.NetCoreApp when version.Major >= 5:
                // .NET 5 and later is .NET, and still .NET Core for code that tests for that.
                symbols.Add("NET");
                symbols.Add($"NET{version.Major}_{version.Minor}");
                symbols.AddRange(Enumerable.Range(5, version.Major - 4).Select(x => $"NET{x}_0{OrGreaterSuffix}"));
                symbols.Add("NETCOREAPP");
                symbols.AddRange(NetCoreVersions.Select(x => $"NETCOREAPP{x.Major}_{x.Minor}{OrGreaterSuffix}"));
                symbols.AddRange(GetPlatformSymbols(framework, platformVersion, supportedPlatformVersions));
                break;
            case FrameworkConstants.FrameworkIdentifiers.NetCoreApp:
                symbols.Add("NETCOREAPP");
                symbols.Add($"NETCOREAPP{version.Major}_{version.Minor}");
                symbols.AddRange(NetCoreVersions.Where(x => x <= Shorten(version)).Select(x => $"NETCOREAPP{x.Major}_{x.Minor}{OrGreaterSuffix}"));
                break;
            case FrameworkConstants.FrameworkIdentifiers.NetStandard:
                symbols.Add("NETSTANDARD");
                symbols.Add($"NETSTANDARD{version.Major}_{version.Minor}");
                symbols.AddRange(NetStandardVersions.Where(x => x <= Shorten(version)).Select(x => $"NETSTANDARD{x.Major}_{x.Minor}{OrGreaterSuffix}"));
                break;
            case FrameworkConstants.FrameworkIdentifiers.Net:
                symbols.Add("NETFRAMEWORK");
                symbols.Add("NET" + GetFrameworkDigits(version));
                symbols.AddRange(NetFrameworkVersions.Where(x => x <= Shorten(version)).Select(x => $"NET{GetFrameworkDigits(x)}{OrGreaterSuffix}"));
                break;
        }

        return symbols.Distinct(StringComparer.Ordinal).ToValueArray();
    }

    private static IEnumerable<string> GetPlatformSymbols(NuGetFramework framework, string? platformVersion, IEnumerable<string>? supportedPlatformVersions)
    {
        // A platform, such as windows in net8.0-windows, is defined by its name, by its name with its version as MSBuild has it, such as WINDOWS7_0 for the default version of net8.0-windows,
        // and by its name with each version that the SDK supports up to that one, such as WINDOWS7_0_OR_GREATER.
        if (!framework.HasPlatform)
        {
            yield break;
        }

        var platform = framework.Platform.ToUpperInvariant();
        yield return platform;
        var versionText = platformVersion ?? (framework.PlatformVersion > FrameworkConstants.EmptyVersion ? framework.PlatformVersion.ToString() : null);
        if (versionText == null || !TryParse(versionText, out var platformVersionNumber))
        {
            yield break;
        }

        yield return platform + versionText.Replace('.', '_');
        foreach (var supported in (supportedPlatformVersions ?? [versionText]).Distinct(StringComparer.Ordinal))
        {
            if (TryParse(supported, out var supportedVersion) && supportedVersion <= platformVersionNumber)
            {
                yield return platform + supported.Replace('.', '_') + OrGreaterSuffix;
            }
        }
    }

    private static bool TryParse(string text, out Version version)
    {
        // MSBuild compares versions with the parts that are left out as zeros, so that 7.0 is 7.0.0.0.
        if (Version.TryParse(text.Contains('.', StringComparison.Ordinal) ? text : text + ".0", out var parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
            return true;
        }

        version = FrameworkConstants.EmptyVersion;
        return false;
    }

    private static Version Shorten(Version version)
    {
        // A version of a framework is given with four parts, of which only those that are set count.
        return version.Revision > 0 ? version : version.Build > 0 ? new Version(version.Major, version.Minor, version.Build) : new Version(version.Major, version.Minor);
    }

    private static string GetFrameworkDigits(Version version)
    {
        // .NET Framework 4.7.2 is NET472, and 4.0 is NET40.
        return version.Build > 0 ? $"{version.Major}{version.Minor}{version.Build}" : $"{version.Major}{version.Minor}";
    }
}
