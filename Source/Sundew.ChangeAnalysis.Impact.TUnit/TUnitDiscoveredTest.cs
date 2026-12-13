// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitDiscoveredTest.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using Sundew.Base;

/// <summary>
/// A test that the TUnit test application lists with <c>--list-tests json</c>: a test method, or one variation of it, such as a row of its arguments.
/// </summary>
/// <param name="Uid">The identifier that selects the test with <c>--filter-uid</c>.</param>
/// <param name="Namespace">The namespace of the test class, which is empty for the global namespace.</param>
/// <param name="ClassName">The name of the test class, its nested classes separated by <c>+</c>, without the arity of a generic class and the arguments of the class.</param>
/// <param name="MethodName">The name of the test method.</param>
public sealed record TUnitDiscoveredTest(string Uid, string Namespace, string ClassName, string MethodName)
{
    private const string TestsProperty = "tests";
    private const string UidProperty = "uid";
    private const string TypeProperty = "type";
    private const string NamespaceProperty = "namespace";
    private const string TypeNameProperty = "typeName";
    private const string MethodNameProperty = "methodName";
    private const char NestedSeparator = '+';
    private const char ArityPrefix = '`';
    private const char ArgumentsStart = '(';

    /// <summary>
    /// Reads the tests from the output of <c>--list-tests json</c>.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The tests, or what is wrong with the file.</returns>
    public static R<ImmutableArray<TUnitDiscoveredTest>, string> Read(string path)
    {
        if (!File.Exists(path))
        {
            return R.Error($"The file of the discovered tests '{path}' does not exist. Write it with the option --list-tests json of the test application.");
        }

        try
        {
            // The output of a command may start with what the command writes before the tests, such as the output of a build, whose lines may have braces too. The tests start on a line of their own.
            var text = File.ReadAllText(path);
            var start = text.StartsWith('{') ? 0 : text.IndexOf("\n{", StringComparison.Ordinal) + 1;
            using var document = JsonDocument.Parse(text[start..]);
            if (!document.RootElement.TryGetProperty(TestsProperty, out var tests) || tests.ValueKind != JsonValueKind.Array)
            {
                return R.Error($"The file of the discovered tests '{path}' has no '{TestsProperty}'. Write it with the option --list-tests json of the test application.");
            }

            var discoveredTests = ImmutableArray.CreateBuilder<TUnitDiscoveredTest>();
            foreach (var test in tests.EnumerateArray())
            {
                if (GetString(test, UidProperty) is not { } uid
                    || !test.TryGetProperty(TypeProperty, out var type)
                    || GetString(type, TypeNameProperty) is not { } typeName
                    || GetString(type, MethodNameProperty) is not { } methodName)
                {
                    return R.Error($"A test of the file of the discovered tests '{path}' has no '{UidProperty}', '{TypeProperty}.{TypeNameProperty}' or '{TypeProperty}.{MethodNameProperty}'.");
                }

                discoveredTests.Add(new TUnitDiscoveredTest(uid, GetString(type, NamespaceProperty) ?? string.Empty, GetClassName(typeName), methodName));
            }

            return R.Success(discoveredTests.ToImmutable());
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return R.Error($"The file of the discovered tests '{path}' could not be read: {exception.Message}");
        }
    }

    /// <summary>
    /// Gets the key that is the same for a test and the tests it stands for.
    /// </summary>
    /// <param name="test">The test.</param>
    /// <returns>The key.</returns>
    internal static (string Namespace, string ClassName, string MethodName) GetKey(TUnitTest test)
    {
        return (test.Namespace, test.ClassName, test.MethodName);
    }

    /// <summary>
    /// Gets the key that is the same for this test and the test it is one of.
    /// </summary>
    /// <returns>The key.</returns>
    internal (string Namespace, string ClassName, string MethodName) GetKey()
    {
        return (this.Namespace, this.ClassName, this.MethodName);
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    private static string GetClassName(string typeName)
    {
        // The name of a class that takes arguments ends with them, such as OrderTests(x), and a generic class has its arity, such as RepositoryTests`1.
        var argumentsStart = typeName.IndexOf(ArgumentsStart, StringComparison.Ordinal);
        var name = argumentsStart < 0 ? typeName : typeName[..argumentsStart];
        return string.Join(NestedSeparator, name.Split(NestedSeparator).Select(x => x.IndexOf(ArityPrefix, StringComparison.Ordinal) is var arityIndex and >= 0 ? x[..arityIndex] : x));
    }
}
