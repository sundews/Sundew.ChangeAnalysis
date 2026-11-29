// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Finds the TUnit tests of a project, so that an impact analysis reports the tests that are impacted by a change.
/// A test is impacted by what the test method references, and also by what TUnit runs on its behalf, which the test depends on:
/// <list type="bullet">
/// <item>The test class, which TUnit creates for the test: its constructors, its initializers and its base classes.</item>
/// <item>The hooks that run before and after the test: those of the test class and its base classes, those of the assembly and those that are global.</item>
/// <item>The data sources of the test and of the test class that are named by a string, and the properties that TUnit injects.</item>
/// </list>
/// </summary>
public sealed class TUnitEntryPointProvider : IEntryPointProvider
{
    /// <summary>
    /// The kind of the entry points of this provider: the name that identifies TUnit tests in an index.
    /// </summary>
    public const string TUnitKind = "TUnit";

    private const string CoreAssemblyName = "TUnit.Core";
    private const string FrameworkAssemblyPrefix = "TUnit";
    private const string BaseTestAttributeName = "BaseTestAttribute";
    private const string HookAttributeName = "HookAttribute";
    private const string BeforeEveryAttributeName = "BeforeEveryAttribute";
    private const string AfterEveryAttributeName = "AfterEveryAttribute";
    private const string InheritsTestsAttributeName = "InheritsTestsAttribute";
    private const string MethodDataSourceAttributeName = "MethodDataSourceAttribute";
    private const string DataSourceAttributeInterfaceName = "IDataSourceAttribute";
    private const string TestHookTypeName = "Test";
    private const string ClassHookTypeName = "Class";
    private const string AssemblyHookTypeName = "Assembly";

    private enum HookScope
    {
        None,
        Class,
        Assembly,
        Global,
    }

    /// <summary>
    /// Gets the name that identifies TUnit tests in an index.
    /// </summary>
    public string Kind => TUnitKind;

    /// <summary>
    /// Gets the values that make up the specified test besides its symbol and its name.
    /// </summary>
    /// <param name="entryPoint">A test that this provider found.</param>
    /// <returns>The name of the assembly, the namespace, the name of the test class and the name of the test method.</returns>
    public ImmutableArray<string> GetValues(EntryPoint entryPoint)
    {
        return entryPoint is TUnitTest test ? ImmutableArray.Create(test.AssemblyName, test.Namespace, test.ClassName, test.MethodName) : ImmutableArray<string>.Empty;
    }

    /// <summary>
    /// Creates a test from what an index stores about it.
    /// </summary>
    /// <param name="symbol">The id of the test method.</param>
    /// <param name="name">The full name of the test.</param>
    /// <param name="values">The values that <see cref="GetValues"/> returned for the test.</param>
    /// <returns>The test, or <c>null</c> when the values are not those of a test.</returns>
    public EntryPoint? Create(SymbolId symbol, string name, ImmutableArray<string> values)
    {
        return values is [var assemblyName, var @namespace, var className, var methodName] ? new TUnitTest(symbol, name, assemblyName, @namespace, className, methodName) : null;
    }

    /// <summary>
    /// Gets the TUnit tests that the specified project declares.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The tests of the project, none when the project does not reference TUnit.</returns>
    public IEnumerable<EntryPointDeclaration> GetEntryPoints(CodeProject project, CancellationToken cancellationToken)
    {
        var assembly = project.Compilation.Assembly;
        if (!ReferencesTUnit(assembly))
        {
            yield break;
        }

        // The hooks that are not bound to a class run for every test of the assembly. Global hooks also run when another assembly declares them.
        var types = GetTypes(assembly.GlobalNamespace).ToList();
        var hooks = types.SelectMany(GetHooks).ToList();
        var assemblyHooks = hooks.Where(x => x.Scope is HookScope.Assembly or HookScope.Global).Select(x => (ISymbol)x.Method)
            .Concat(project.Compilation.SourceModule.ReferencedAssemblySymbols
                .Where(x => !x.Name.StartsWith(FrameworkAssemblyPrefix, StringComparison.Ordinal) && ReferencesTUnit(x))
                .SelectMany(x => GetTypes(x.GlobalNamespace))
                .SelectMany(GetHooks)
                .Where(x => x.Scope == HookScope.Global)
                .Select(x => (ISymbol)x.Method))
            .ToList();
        foreach (var type in types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsStatic)
            {
                continue;
            }

            var testMethods = GetTestMethods(type);
            if (testMethods.Count == 0)
            {
                continue;
            }

            var classDependencies = GetClassDependencies(type).Concat(assemblyHooks).ToList();
            var @namespace = type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString();
            var className = GetClassName(type);
            foreach (var testMethod in testMethods)
            {
                if (!SymbolId.TryCreate(testMethod, out var symbolId))
                {
                    continue;
                }

                var name = @namespace.Length == 0 ? $"{className}.{testMethod.Name}" : $"{@namespace}.{className}.{testMethod.Name}";
                var dependencies = classDependencies
                    .Concat(GetNamedDataSources(testMethod, type))
                    .Concat(testMethod.Parameters.SelectMany(x => GetNamedDataSources(x, type)))
                    .Distinct(SymbolEqualityComparer.Default);
                yield return new EntryPointDeclaration(new TUnitTest(symbolId, name, assembly.Name, @namespace, className, testMethod.Name), testMethod, dependencies.ToImmutableArray());
            }
        }
    }

    private static bool ReferencesTUnit(IAssemblySymbol assembly)
    {
        return assembly.Modules.Any(x => x.ReferencedAssemblies.Any(reference => reference.Name == CoreAssemblyName));
    }

    private static IEnumerable<INamedTypeSymbol> GetTypes(INamespaceOrTypeSymbol container)
    {
        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol @namespace:
                    foreach (var type in GetTypes(@namespace))
                    {
                        yield return type;
                    }

                    break;
                case INamedTypeSymbol type:
                    yield return type;
                    foreach (var nestedType in GetTypes(type))
                    {
                        yield return nestedType;
                    }

                    break;
            }
        }
    }

    private static string GetClassName(INamedTypeSymbol type)
    {
        return type.ContainingType == null ? type.Name : $"{GetClassName(type.ContainingType)}+{type.Name}";
    }

    private static bool IsTUnitType(INamedTypeSymbol type, string name)
    {
        return type.Name == name && type.ContainingNamespace is { Name: "Core", ContainingNamespace: { Name: "TUnit", ContainingNamespace.IsGlobalNamespace: true } };
    }

    private static bool IsOrDerivesFrom(INamedTypeSymbol? type, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (IsTUnitType(current, name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(ISymbol symbol, string name)
    {
        return symbol.GetAttributes().Any(x => IsOrDerivesFrom(x.AttributeClass, name));
    }

    private static IEnumerable<INamedTypeSymbol> GetHierarchy(INamedTypeSymbol type)
    {
        for (var current = type; current != null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            yield return current;
        }
    }

    private static List<IMethodSymbol> GetTestMethods(INamedTypeSymbol type)
    {
        // A class runs the tests it declares, and those of its base classes when it says that it inherits tests.
        var hierarchy = GetHierarchy(type).ToList();
        var declaringTypes = hierarchy.Any(x => HasAttribute(x, InheritsTestsAttributeName)) ? hierarchy : hierarchy.Take(1);
        var testMethods = new List<IMethodSymbol>();
        foreach (var method in declaringTypes.SelectMany(x => x.GetMembers().OfType<IMethodSymbol>()))
        {
            // A test that a derived class overrides is the test of the derived class.
            if (method.MethodKind == MethodKind.Ordinary && HasAttribute(method, BaseTestAttributeName) && !testMethods.Any(x => IsOverrideOf(x, method)))
            {
                testMethods.Add(method);
            }
        }

        return testMethods;
    }

    private static bool IsOverrideOf(IMethodSymbol method, IMethodSymbol overriddenMethod)
    {
        for (var current = method.OverriddenMethod; current != null; current = current.OverriddenMethod)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, overriddenMethod.OriginalDefinition))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<(IMethodSymbol Method, HookScope Scope)> GetHooks(INamedTypeSymbol type)
    {
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            var scope = method.GetAttributes().Select(GetHookScope).DefaultIfEmpty(HookScope.None).Max();
            if (scope != HookScope.None)
            {
                yield return (method, scope);
            }
        }
    }

    private static HookScope GetHookScope(AttributeData attribute)
    {
        if (!IsOrDerivesFrom(attribute.AttributeClass, HookAttributeName))
        {
            return HookScope.None;
        }

        // A hook that is declared for every test, class or assembly runs regardless of where it is declared.
        if (IsOrDerivesFrom(attribute.AttributeClass, BeforeEveryAttributeName) || IsOrDerivesFrom(attribute.AttributeClass, AfterEveryAttributeName))
        {
            return HookScope.Global;
        }

        // The hook type is an enum, whose members are found by their values, so that the values do not have to be known here.
        var hookType = attribute.ConstructorArguments.FirstOrDefault(x => x.Kind == TypedConstantKind.Enum);
        var hookTypeName = hookType.Type?.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(x => x.HasConstantValue && Equals(x.ConstantValue, hookType.Value))?.Name;
        return hookTypeName switch
        {
            TestHookTypeName or ClassHookTypeName => HookScope.Class,
            AssemblyHookTypeName => HookScope.Assembly,
            _ => HookScope.Global,
        };
    }

    private static IEnumerable<ISymbol> GetClassDependencies(INamedTypeSymbol type)
    {
        // TUnit creates the test class for each test. That uses what the class is made of, which the analysis follows from the class.
        yield return type;
        foreach (var current in GetHierarchy(type))
        {
            foreach (var dataSource in GetNamedDataSources(current, type))
            {
                yield return dataSource;
            }

            foreach (var (hook, scope) in GetHooks(current))
            {
                if (scope == HookScope.Class)
                {
                    yield return hook;
                }
            }

            foreach (var member in current.GetMembers())
            {
                switch (member)
                {
                    case IMethodSymbol { MethodKind: MethodKind.Constructor } constructor:
                        foreach (var dataSource in constructor.Parameters.SelectMany(x => GetNamedDataSources(x, type)))
                        {
                            yield return dataSource;
                        }

                        break;
                    case IPropertySymbol property when property.GetAttributes().Any(x => x.AttributeClass?.AllInterfaces.Any(@interface => IsTUnitType(@interface, DataSourceAttributeInterfaceName)) == true):
                        // TUnit sets the properties that have a data source for each test.
                        yield return property;
                        foreach (var dataSource in GetNamedDataSources(property, type))
                        {
                            yield return dataSource;
                        }

                        break;
                }
            }
        }
    }

    private static IEnumerable<ISymbol> GetNamedDataSources(ISymbol symbol, INamedTypeSymbol testClass)
    {
        // A data source that is named by a string is not a reference in code: [MethodDataSource("Orders")] or [MethodDataSource(typeof(Data), "Orders")].
        foreach (var attribute in symbol.GetAttributes())
        {
            if (!IsOrDerivesFrom(attribute.AttributeClass, MethodDataSourceAttributeName))
            {
                continue;
            }

            var sourceType = attribute.AttributeClass is { IsGenericType: true, TypeArguments: [INamedTypeSymbol typeArgument] } ? typeArgument : null;
            string? name = null;
            foreach (var argument in attribute.ConstructorArguments)
            {
                switch (argument)
                {
                    case { Kind: TypedConstantKind.Type, Value: INamedTypeSymbol type }:
                        sourceType = type;
                        break;
                    case { Kind: TypedConstantKind.Primitive, Value: string text }:
                        name ??= text;
                        break;
                }
            }

            if (name == null)
            {
                continue;
            }

            foreach (var member in GetHierarchy(sourceType ?? testClass).SelectMany(x => x.GetMembers(name)))
            {
                yield return member;
            }
        }
    }
}
