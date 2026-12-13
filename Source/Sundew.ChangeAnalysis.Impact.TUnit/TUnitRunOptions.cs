// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitRunOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// The options of the TUnit test application that run tests in one run.
/// </summary>
internal static class TUnitRunOptions
{
    private const string TreeNodeFilterOption = "--treenode-filter";
    private const string FilterUidOption = "--filter-uid";
    private const string IgnoreExitCodeOption = "--ignore-exit-code";

    // The test application fails with this exit code when the filter selects no test.
    private const string NoTestsExitCode = "8";

    // A path whose names cannot be those of an assembly, a namespace, a class and a method.
    private const string FilterOfNone = "/-/-/-/-";
    private const int MaximumTestsInNote = 5;

    /// <summary>
    /// Gets the options that run the specified tests.
    /// </summary>
    /// <param name="impactedEntryPoints">The tests to run, or <c>null</c> for every test.</param>
    /// <param name="entryPoints">Every test that the analysis found.</param>
    /// <param name="discoveredTests">The tests that the test application discovered, or <c>null</c> when they were not given.</param>
    /// <returns>The options.</returns>
    public static RunOptions Get(IReadOnlyList<EntryPoint>? impactedEntryPoints, IReadOnlyList<EntryPoint> entryPoints, ImmutableArray<TUnitDiscoveredTest>? discoveredTests)
    {
        // A test that stands for every test, such as a builder of tests that are not found, has the filter of all.
        var filterOfAll = TUnitTreeNodeFilter.GetFilterOfAll(null);
        var tests = impactedEntryPoints?.OfType<TUnitTest>().ToArray();
        if (tests == null || tests.Any(x => x.TreeNodeFilter == filterOfAll))
        {
            return new RunOptions([TreeNodeFilterOption, filterOfAll]);
        }

        if (discoveredTests is { } discovered)
        {
            return GetByUid(tests, entryPoints, discovered);
        }

        return GetByTreeNodeFilter(tests, null);
    }

    private static RunOptions GetByTreeNodeFilter(IReadOnlyList<TUnitTest> tests, string? note)
    {
        if (tests.Count == 0)
        {
            return GetNone(null);
        }

        // The test application takes one filter, and a filter selects the tests of one class exactly. The filter of the tests of several classes selects their methods in any of the classes.
        var filters = TUnitTreeNodeFilter.Create(tests);
        return filters.Length == 1
            ? new RunOptions([TreeNodeFilterOption, filters[0].Filter], note)
            : new RunOptions(
                [TreeNodeFilterOption, TUnitTreeNodeFilter.Combine([.. tests])],
                JoinNotes(note, $"The impacted tests are in {filters.Length} classes, and the filter that selects them in one run also selects the tests of their methods in the other classes. The discovered tests, given with --entry-points tunit#<file>, select exactly the impacted ones."));
    }

    private static RunOptions GetByUid(IReadOnlyList<TUnitTest> tests, IReadOnlyList<EntryPoint> entryPoints, ImmutableArray<TUnitDiscoveredTest> discoveredTests)
    {
        // An impacted test that was not discovered means that the discovered tests are not those of the build that was analyzed, so they are not used.
        var discoveredKeys = discoveredTests.Select(x => x.GetKey()).ToHashSet();
        var undiscoveredTests = tests.Where(x => !discoveredKeys.Contains(TUnitDiscoveredTest.GetKey(x))).ToArray();
        if (undiscoveredTests.Length > 0)
        {
            return GetByTreeNodeFilter(
                tests,
                $"{undiscoveredTests.Length} impacted {(undiscoveredTests.Length == 1 ? "test is" : "tests are")} not among the discovered tests, which may come from another build, so the tests are selected by their names: {string.Join(", ", undiscoveredTests.Take(MaximumTestsInNote).Select(x => x.TreeNodeFilter))}{(undiscoveredTests.Length > MaximumTestsInNote ? $" and {undiscoveredTests.Length - MaximumTestsInNote} more" : string.Empty)}.");
        }

        // A discovered test that the analysis does not know, such as one that a test source registers when it runs, may be impacted by any change, so it is always run.
        var knownTests = entryPoints.OfType<TUnitTest>().Select(TUnitDiscoveredTest.GetKey).ToHashSet();
        var impactedTests = tests.Select(TUnitDiscoveredTest.GetKey).ToHashSet();
        var unknownTests = discoveredTests.Where(x => !knownTests.Contains(x.GetKey())).ToArray();
        var uids = discoveredTests.Where(x => impactedTests.Contains(x.GetKey())).Concat(unknownTests).Select(x => x.Uid).Distinct().ToArray();
        var note = unknownTests.Length == 0
            ? null
            : $"{unknownTests.Length} discovered {(unknownTests.Length == 1 ? "test is" : "tests are")} not known to the analysis, so what impacts {(unknownTests.Length == 1 ? "it" : "them")} is not known and {(unknownTests.Length == 1 ? "it is" : "they are")} run: {string.Join(", ", unknownTests.Take(MaximumTestsInNote).Select(x => x.Uid))}{(unknownTests.Length > MaximumTestsInNote ? $" and {unknownTests.Length - MaximumTestsInNote} more" : string.Empty)}.";
        return uids.Length == 0 ? GetNone(note) : new RunOptions([FilterUidOption, .. uids], note);
    }

    private static string? JoinNotes(string? first, string second)
    {
        return first == null ? second : $"{first} {second}";
    }

    private static RunOptions GetNone(string? note)
    {
        // The run selects no test, and succeeds.
        return new RunOptions([TreeNodeFilterOption, FilterOfNone, IgnoreExitCodeOption, NoTestsExitCode], note);
    }
}
