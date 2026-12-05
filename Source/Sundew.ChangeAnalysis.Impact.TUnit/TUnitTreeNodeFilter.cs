// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitTreeNodeFilter.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

/// <summary>
/// A filter that selects tests of a test class when it is passed to the test application of an assembly as <c>--treenode-filter</c>,
/// for example <c>dotnet run --project Tests -- --treenode-filter "/Tests/Tests.Orders/OrderTests/(Places|Cancels)"</c>.
/// </summary>
/// <param name="AssemblyName">The name of the assembly whose test application the filter is for.</param>
/// <param name="Filter">The filter.</param>
public sealed record TUnitTreeNodeFilter(string AssemblyName, string Filter)
{
    private const string Any = "*";
    private const string Or = "|";

    /// <summary>
    /// Creates the filters that select exactly the specified tests. A filter selects tests of a single test class, so there is a filter for each class.
    /// </summary>
    /// <param name="tests">The tests.</param>
    /// <returns>The filters, ordered by assembly, namespace and class.</returns>
    public static ImmutableArray<TUnitTreeNodeFilter> Create(IEnumerable<TUnitTest> tests)
    {
        return tests
            .GroupBy(x => (x.AssemblyName, x.Namespace, x.ClassName))
            .OrderBy(x => x.Key.AssemblyName, StringComparer.Ordinal)
            .ThenBy(x => x.Key.Namespace, StringComparer.Ordinal)
            .ThenBy(x => x.Key.ClassName, StringComparer.Ordinal)
            .Select(x =>
            {
                var methodNames = x.Select(test => test.MethodName).Distinct().OrderBy(methodName => methodName, StringComparer.Ordinal).ToArray();
                var methods = methodNames.Length == 1 ? methodNames[0] : $"({string.Join(Or, methodNames)})";
                return new TUnitTreeNodeFilter(x.Key.AssemblyName, GetFilter(x.Key.AssemblyName, x.Key.Namespace, x.Key.ClassName, methods));
            })
            .ToImmutableArray();
    }

    /// <summary>
    /// Gets the filter that selects every test of the specified assembly.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly, or <c>null</c> for any.</param>
    /// <returns>The filter, such as <c>/Tests/*/*/*</c>.</returns>
    public static string GetFilterOfAll(string? assemblyName)
    {
        return $"/{assemblyName ?? Any}/{Any}/{Any}/{Any}";
    }

    /// <summary>
    /// Gets the filter for the specified parts of the path of a test.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="namespace">The namespace.</param>
    /// <param name="className">The name of the class.</param>
    /// <param name="methods">The name of the test method, or an expression that selects several.</param>
    /// <returns>The filter.</returns>
    internal static string GetFilter(string assemblyName, string @namespace, string className, string methods)
    {
        return $"/{assemblyName}/{(@namespace.Length == 0 ? Any : @namespace)}/{className}/{methods}";
    }
}
