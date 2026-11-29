// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestPackages.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Writes sample packages, reads them back and compares them.
/// </summary>
internal static class TestPackages
{
    /// <summary>
    /// Writes a sample package into a folder of its own and reads it back.
    /// </summary>
    /// <param name="sample">The sample package.</param>
    /// <param name="directory">The directory of the test.</param>
    /// <param name="commit">The commit that the manifest names.</param>
    /// <returns>The package.</returns>
    public static Package Read(SamplePackage sample, TemporaryDirectory directory, string commit = "0123456789abcdef")
    {
        var path = sample.Write(directory.Create(Guid.NewGuid().ToString("N")), commit);
        return PackageReader.ReadPackage(path).TryGet(out var package, out var error) ? package : throw new InvalidOperationException(error.Message);
    }

    /// <summary>
    /// Compares two sample packages.
    /// </summary>
    /// <param name="before">The base package.</param>
    /// <param name="after">The package.</param>
    /// <param name="options">The options, or <c>null</c> for the default options.</param>
    /// <returns>The comparison.</returns>
    public static PackageComparison Compare(SamplePackage before, SamplePackage after, PackageComparisonOptions? options = null)
    {
        using var directory = new TemporaryDirectory();
        return PackageComparer.Compare(Read(before, directory, "1111111111"), Read(after, directory, "2222222222"), options);
    }

    /// <summary>
    /// Formats the findings of a comparison as the id of their rule, their subject and their frameworks.
    /// </summary>
    /// <param name="comparison">The comparison.</param>
    /// <returns>The findings.</returns>
    public static IReadOnlyList<string> Format(PackageComparison comparison)
    {
        return comparison.Findings.Select(x => $"{x.Rule.Id} {x.Subject}{(x.Frameworks.Count > 0 ? " " + string.Join(",", x.Frameworks) : string.Empty)}").ToList();
    }

    /// <summary>
    /// Writes sample packages into a directory, as a folder of packages.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="samples">The sample packages.</param>
    /// <returns>The full path of the directory.</returns>
    public static string WriteAll(string directory, params SamplePackage[] samples)
    {
        foreach (var sample in samples)
        {
            sample.Write(directory);
        }

        return Path.GetFullPath(directory);
    }
}
