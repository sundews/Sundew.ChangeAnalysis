// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitAssemblyEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// Finds the TUnit tests of a compiled assembly: the counterpart of <see cref="TUnitEntryPointProvider"/> for an index that is read from an assembly.
/// A test depends on the same things: its test class, the hooks that run for it, the data sources that are named by a string and the properties TUnit injects.
/// </summary>
public sealed class TUnitAssemblyEntryPointProvider : IAssemblyEntryPointProvider
{
    private const string CoreAssemblyName = "TUnit.Core";
    private const string CoreNamespace = "TUnit.Core";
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
    private const string ObjectTypeName = "System.Object";
    private const char ArityPrefix = '`';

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
    public string Kind => TUnitEntryPointProvider.TUnitKind;

    /// <summary>
    /// Gets the TUnit tests that the specified assembly declares.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="referencedProjects">The assemblies of the projects of the code base that the project of the assembly references.</param>
    /// <returns>The tests of the assembly, none when it does not reference TUnit.</returns>
    public IEnumerable<AssemblyEntryPoint> GetEntryPoints(AssemblyDefinition assembly, IReadOnlyList<AssemblyDefinition> referencedProjects)
    {
        var module = assembly.MainModule;
        if (!ReferencesTUnit(module))
        {
            yield break;
        }

        // The hooks that are not bound to a class run for every test of the assembly. Global hooks also run when a referenced project declares them.
        var types = AssemblyIndexer.GetDeclaredTypes(assembly).ToList();
        var assemblyHooks = types.SelectMany(GetHooks).Where(x => x.Scope is HookScope.Assembly or HookScope.Global).Select(x => (IMemberDefinition)x.Method)
            .Concat(referencedProjects
                .Where(x => ReferencesTUnit(x.MainModule))
                .SelectMany(AssemblyIndexer.GetDeclaredTypes)
                .SelectMany(GetHooks)
                .Where(x => x.Scope == HookScope.Global)
                .Select(x => (IMemberDefinition)x.Method))
            .ToList();
        foreach (var type in types)
        {
            if (!type.IsClass || type.IsAbstract || type.IsValueType || type.IsInterface)
            {
                continue;
            }

            var testMethods = GetTestMethods(type);
            if (testMethods.Count == 0)
            {
                continue;
            }

            var classDependencies = GetClassDependencies(type).Concat(assemblyHooks).ToList();
            var @namespace = GetNamespace(type);
            var className = GetClassName(type);
            foreach (var testMethod in testMethods)
            {
                var name = @namespace.Length == 0 ? $"{className}.{testMethod.Name}" : $"{@namespace}.{className}.{testMethod.Name}";
                var dependencies = classDependencies
                    .Concat(GetNamedDataSources(testMethod, type))
                    .Concat(testMethod.Parameters.SelectMany(x => GetNamedDataSources(x, type)))
                    .Distinct()
                    .ToImmutableArray();
                yield return new AssemblyEntryPoint(name, [assembly.Name.Name, @namespace, className, testMethod.Name], testMethod, dependencies);
            }
        }
    }

    private static bool ReferencesTUnit(ModuleDefinition module)
    {
        return module.AssemblyReferences.Any(x => x.Name == CoreAssemblyName);
    }

    private static TypeDefinition? TryResolve(TypeReference? type)
    {
        if (type == null || type is GenericParameter)
        {
            return null;
        }

        try
        {
            return type as TypeDefinition ?? type.Resolve();
        }
        catch (Exception exception) when (exception is AssemblyResolutionException or IOException or BadImageFormatException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string GetNamespace(TypeDefinition type)
    {
        var outermostType = type;
        while (outermostType.DeclaringType != null)
        {
            outermostType = outermostType.DeclaringType;
        }

        return outermostType.Namespace ?? string.Empty;
    }

    private static string GetName(TypeReference type)
    {
        // The name of a generic type has the number of its type parameters, which the name it is written with does not.
        var arityIndex = type.Name.IndexOf(ArityPrefix);
        return arityIndex < 0 ? type.Name : type.Name.Substring(0, arityIndex);
    }

    private static string GetClassName(TypeDefinition type)
    {
        return type.DeclaringType == null ? GetName(type) : $"{GetClassName(type.DeclaringType)}+{GetName(type)}";
    }

    private static bool IsTUnitType(TypeReference type, string name)
    {
        return GetName(type) == name && type.Namespace == CoreNamespace;
    }

    private static bool IsOrDerivesFrom(TypeReference? type, string name)
    {
        for (var current = type; current != null; current = TryResolve(current)?.BaseType)
        {
            if (IsTUnitType(current, name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(ICustomAttributeProvider attributeProvider, string name)
    {
        return attributeProvider.HasCustomAttributes && attributeProvider.CustomAttributes.Any(x => IsOrDerivesFrom(x.AttributeType, name));
    }

    private static IEnumerable<TypeDefinition> GetHierarchy(TypeDefinition type)
    {
        for (var current = type; current != null && current.FullName != ObjectTypeName; current = TryResolve(current.BaseType))
        {
            yield return current;
        }
    }

    private static List<MethodDefinition> GetTestMethods(TypeDefinition type)
    {
        // A class runs the tests it declares, and those of its base classes when it says that it inherits tests.
        var hierarchy = GetHierarchy(type).ToList();
        var declaringTypes = hierarchy.Any(x => HasAttribute(x, InheritsTestsAttributeName)) ? hierarchy : hierarchy.Take(1);
        var testMethods = new List<MethodDefinition>();
        foreach (var method in declaringTypes.SelectMany(x => x.Methods))
        {
            // A test that a derived class overrides is the test of the derived class.
            if (!method.IsConstructor
                && method.SemanticsAttributes == MethodSemanticsAttributes.None
                && HasAttribute(method, BaseTestAttributeName)
                && !testMethods.Any(x => IsOverrideOf(x, method)))
            {
                testMethods.Add(method);
            }
        }

        return testMethods;
    }

    private static bool IsOverrideOf(MethodDefinition method, MethodDefinition overriddenMethod)
    {
        return method != overriddenMethod
               && method.IsVirtual
               && !method.IsNewSlot
               && overriddenMethod.IsVirtual
               && method.Name == overriddenMethod.Name
               && method.Parameters.Count == overriddenMethod.Parameters.Count
               && GetHierarchy(method.DeclaringType).Skip(1).Contains(overriddenMethod.DeclaringType);
    }

    private static IEnumerable<(MethodDefinition Method, HookScope Scope)> GetHooks(TypeDefinition type)
    {
        foreach (var method in type.Methods)
        {
            if (!method.HasCustomAttributes)
            {
                continue;
            }

            var scope = method.CustomAttributes.Select(GetHookScope).DefaultIfEmpty(HookScope.None).Max();
            if (scope != HookScope.None)
            {
                yield return (method, scope);
            }
        }
    }

    private static HookScope GetHookScope(CustomAttribute attribute)
    {
        if (!IsOrDerivesFrom(attribute.AttributeType, HookAttributeName))
        {
            return HookScope.None;
        }

        // A hook that is declared for every test, class or assembly runs regardless of where it is declared.
        if (IsOrDerivesFrom(attribute.AttributeType, BeforeEveryAttributeName) || IsOrDerivesFrom(attribute.AttributeType, AfterEveryAttributeName))
        {
            return HookScope.Global;
        }

        // The hook type is an enum, whose members are found by their values, so that the values do not have to be known here.
        string? hookTypeName = null;
        try
        {
            foreach (var argument in attribute.ConstructorArguments)
            {
                var hookType = TryResolve(argument.Type);
                if (hookType is { IsEnum: true } && argument.Value != null)
                {
                    var value = Convert.ToInt64(argument.Value, CultureInfo.InvariantCulture);
                    hookTypeName = hookType.Fields.FirstOrDefault(x => x.HasConstant && x.Constant != null && Convert.ToInt64(x.Constant, CultureInfo.InvariantCulture) == value)?.Name;
                    break;
                }
            }
        }
        catch (Exception exception) when (exception is AssemblyResolutionException or InvalidCastException or FormatException or NotSupportedException)
        {
            hookTypeName = null;
        }

        return hookTypeName switch
        {
            TestHookTypeName or ClassHookTypeName => HookScope.Class,
            AssemblyHookTypeName => HookScope.Assembly,
            _ => HookScope.Global,
        };
    }

    private static IEnumerable<IMemberDefinition> GetClassDependencies(TypeDefinition type)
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

            foreach (var constructor in current.Methods.Where(x => x.IsConstructor && !x.IsStatic))
            {
                foreach (var dataSource in constructor.Parameters.SelectMany(x => GetNamedDataSources(x, type)))
                {
                    yield return dataSource;
                }
            }

            foreach (var property in current.Properties)
            {
                // TUnit sets the properties that have a data source for each test.
                if (property.HasCustomAttributes && property.CustomAttributes.Any(x => ImplementsDataSourceAttribute(x.AttributeType)))
                {
                    yield return property;
                    foreach (var dataSource in GetNamedDataSources(property, type))
                    {
                        yield return dataSource;
                    }
                }
            }
        }
    }

    private static bool ImplementsDataSourceAttribute(TypeReference attributeType)
    {
        var types = new Queue<TypeDefinition>();
        for (var current = TryResolve(attributeType); current != null; current = TryResolve(current.BaseType))
        {
            types.Enqueue(current);
        }

        var visitedTypes = new HashSet<TypeDefinition>();
        while (types.Count > 0)
        {
            foreach (var interfaceImplementation in types.Dequeue().Interfaces)
            {
                if (IsTUnitType(interfaceImplementation.InterfaceType, DataSourceAttributeInterfaceName))
                {
                    return true;
                }

                if (TryResolve(interfaceImplementation.InterfaceType) is { } interfaceDefinition && visitedTypes.Add(interfaceDefinition))
                {
                    types.Enqueue(interfaceDefinition);
                }
            }
        }

        return false;
    }

    private static IEnumerable<IMemberDefinition> GetNamedDataSources(ICustomAttributeProvider attributeProvider, TypeDefinition testClass)
    {
        if (!attributeProvider.HasCustomAttributes)
        {
            yield break;
        }

        // A data source that is named by a string is not a reference in code: [MethodDataSource("Orders")] or [MethodDataSource(typeof(Data), "Orders")].
        foreach (var attribute in attributeProvider.CustomAttributes)
        {
            if (!IsOrDerivesFrom(attribute.AttributeType, MethodDataSourceAttributeName))
            {
                continue;
            }

            var sourceType = attribute.AttributeType is GenericInstanceType { GenericArguments: [var typeArgument] } ? TryResolve(typeArgument) : null;
            string? name = null;
            foreach (var argument in attribute.ConstructorArguments)
            {
                switch (argument.Value)
                {
                    case TypeReference type:
                        sourceType = TryResolve(type);
                        break;
                    case string text:
                        name ??= text;
                        break;
                }
            }

            if (name == null)
            {
                continue;
            }

            foreach (var type in GetHierarchy(sourceType ?? testClass))
            {
                foreach (var member in type.Methods.Where(x => x.Name == name).Cast<IMemberDefinition>()
                             .Concat(type.Properties.Where(x => x.Name == name))
                             .Concat(type.Fields.Where(x => x.Name == name)))
                {
                    yield return member;
                }
            }
        }
    }
}
