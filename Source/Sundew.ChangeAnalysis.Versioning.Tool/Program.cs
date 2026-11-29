// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Sundew.ChangeAnalysis.ToolHost;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Tells whether the changes between two versions of packages are major, minor or patch changes, and checks the versions of the packages against them.
/// The level goes to the standard output on its own, and everything else to the standard error, so that the output can be used as it is.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Failed = 1;
    private const int VersionTooLow = 2;
    private const string ErrorCode = "SVA1001";
    private const string VersionErrorCode = "SVA1002";
    private const string WarningCode = "SVA1003";
    private static readonly ToolDiagnostics Diagnostics = new("Sundew.ChangeAnalysis.Versioning", Console.Error);

    /// <summary>
    /// Runs the tool.
    /// </summary>
    /// <param name="args">The command line arguments, see <see cref="ToolArguments.Usage"/>.</param>
    /// <returns>Zero when the comparison ran, one when it could not run, and two when <c>--check</c> found a version that is too low.</returns>
    public static int Main(string[] args)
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
            return Run(arguments, cancellationTokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            return Fail("The comparison was canceled.");
        }
    }

    private static int Run(ToolArguments arguments, CancellationToken cancellationToken)
    {
        if (!PackageReader.Read(arguments.PackagesPath).TryGet(out var packages, out var packagesError))
        {
            return Fail(packagesError.Message);
        }

        if (!PackageReader.Read(arguments.BaselinePath).TryGet(out var baseline, out var baselineError))
        {
            return Fail(baselineError.Message);
        }

        // The packages that a repository builds depend on each other, and the ones on each side are the versions that go together.
        var globalPackages = new GlobalPackagesFolder(GlobalPackagesFolder.GetDefaultPath());
        var options = new PackageComparisonOptions
        {
            BaseDependencySources = [new PackageSet(baseline), globalPackages],
            DependencySources = [new PackageSet(packages), globalPackages],
        };

        var results = new List<PackageResult>();
        var withoutBaseline = new List<Package>();
        foreach (var package in packages)
        {
            var basePackage = baseline.FirstOrDefault(x => string.Equals(x.Id, package.Id, StringComparison.OrdinalIgnoreCase));
            if (basePackage == null)
            {
                withoutBaseline.Add(package);
                continue;
            }

            var comparison = PackageComparer.Compare(basePackage, package, options, cancellationToken);
            results.Add(new PackageResult(comparison, comparison.GetRequiredLevel(arguments.VersionsBelowOne)));
        }

        var notFound = baseline.Where(x => !packages.Any(package => string.Equals(package.Id, x.Id, StringComparison.OrdinalIgnoreCase))).ToList();
        Report(results, withoutBaseline, notFound);
        if (arguments.ResultFilePath != null)
        {
            var resultFilePath = Path.GetFullPath(arguments.ResultFilePath);
            Directory.CreateDirectory(Path.GetDirectoryName(resultFilePath)!);
            using var stream = new FileStream(resultFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            ResultWriter.Write(stream, arguments, results, withoutBaseline, notFound);
        }

        // Without a baseline there is no level, and nothing is written.
        if (results.Count > 0)
        {
            Console.Out.WriteLine(Format(results.Max(x => x.Comparison.Level)));
        }

        if (!arguments.Check)
        {
            return Succeeded;
        }

        var tooLow = results.Where(x => !x.IsVersionHighEnough).ToList();
        foreach (var result in tooLow)
        {
            var comparison = result.Comparison;
            Diagnostics.WriteError(
                VersionErrorCode,
                $"The version {comparison.Package.Version.ToNormalizedString()} of {comparison.Package.Id} declares {DescribeDeclared(comparison.DeclaredLevel)} against {comparison.BasePackage.Version.ToNormalizedString()}, and its changes need {DescribeDeclared(result.RequiredLevel)}: raise the version to {result.SuggestedVersion}.");
        }

        return tooLow.Count > 0 ? VersionTooLow : Succeeded;
    }

    private static void Report(List<PackageResult> results, List<Package> withoutBaseline, List<Package> notFound)
    {
        foreach (var result in results)
        {
            var comparison = result.Comparison;
            var belowOne = result.RequiredLevel != comparison.Level ? $", which needs {DescribeDeclared(result.RequiredLevel)} below 1.0" : string.Empty;
            Console.Error.WriteLine($"{comparison.Package} against {comparison.BasePackage.Version.ToNormalizedString()}: {DescribeLevel(comparison.Level)}{belowOne}; the version declares {DescribeDeclared(comparison.DeclaredLevel)}.");
            foreach (var finding in comparison.Findings)
            {
                var where = new[] { finding.Assembly ?? string.Empty, string.Join(", ", finding.Frameworks) }.Where(x => x.Length > 0).ToArray();
                Console.Error.WriteLine($"  {finding.Rule.Id} {Format(finding.Level)}: {finding.Message}{(where.Length > 0 ? $" ({string.Join(", ", where)})" : string.Empty)}");
            }

            foreach (var note in comparison.Notes)
            {
                Diagnostics.WriteWarning(WarningCode, note);
            }

            var otherContracts = result.DescribeOtherContracts();
            if (otherContracts.Count > 0)
            {
                Diagnostics.WriteWarning(WarningCode, $"{comparison.Package} has more than its API, which is not compared, so its level is your call for {string.Join(" and ", otherContracts)}.");
            }
        }

        foreach (var package in withoutBaseline)
        {
            Console.Error.WriteLine($"{package} has no package in the baseline, so it has no level: it is a first release.");
        }

        foreach (var package in notFound)
        {
            Console.Error.WriteLine($"{package} of the baseline is not among the packages, so it is not compared.");
        }

        if (results.Count > 0)
        {
            Console.Error.WriteLine($"Versioning: the changes are {Format(results.Max(x => x.Comparison.Level))}, from {results.Count} {(results.Count == 1 ? "package" : "packages")} compared with the baseline.");
        }
    }

    private static string Format(ChangeLevel level)
    {
        return level.ToString().ToLowerInvariant();
    }

    private static string DescribeLevel(ChangeLevel level)
    {
        return level == ChangeLevel.None ? "no change that the comparison sees" : $"{Format(level)} changes";
    }

    private static string DescribeDeclared(ChangeLevel level)
    {
        return level == ChangeLevel.None ? "no change" : $"a {Format(level)} change";
    }

    private static int Fail(string message)
    {
        Diagnostics.WriteError(ErrorCode, message);
        return Failed;
    }
}
