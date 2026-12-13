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
using Mono.Cecil.Cil;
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
    private const string DynamicTestBuilderAttributeName = "DynamicTestBuilderAttribute";
    private const string DynamicTestTypeName = "DynamicTest";
    private const string TestMethodSetterName = "set_TestMethod";
    private const string ExpressionTypeFullName = "System.Linq.Expressions.Expression";
    private const string ExpressionNamespace = "System.Linq.Expressions";
    private const string ExpressionParameterMethodName = "Parameter";
    private const string ExpressionLambdaMethodName = "Lambda";
    private const char CompilerGeneratedNamePrefix = '<';
    private const string CompilerServicesNamespace = "System.Runtime.CompilerServices";
    private const string AsyncStateMachineAttributeName = "AsyncStateMachineAttribute";
    private const string IteratorStateMachineAttributeName = "IteratorStateMachineAttribute";
    private const string MoveNextMethodName = "MoveNext";
    private const string TestHookTypeName = "Test";
    private const string ClassHookTypeName = "Class";
    private const string AssemblyHookTypeName = "Assembly";
    private const string ObjectTypeName = "System.Object";
    private const char ArityPrefix = '`';
    private static readonly string[] FrameworkAssemblyNames = ["System", "Microsoft", "mscorlib", "netstandard", "TUnit"];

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
                // A dynamic test builder is no test. It adds the tests it creates, which are those of the methods that their expressions call.
                if (HasAttribute(testMethod, DynamicTestBuilderAttributeName))
                {
                    foreach (var dynamicTest in GetDynamicTests(assembly, type, testMethod, @namespace, className, assemblyHooks))
                    {
                        yield return dynamicTest;
                    }

                    continue;
                }

                var name = GetName(@namespace, className, testMethod.Name);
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

    private static string GetName(string @namespace, string className, string methodName)
    {
        return @namespace.Length == 0 ? $"{className}.{methodName}" : $"{@namespace}.{className}.{methodName}";
    }

    private static IEnumerable<AssemblyEntryPoint> GetDynamicTests(AssemblyDefinition assembly, TypeDefinition builderClass, MethodDefinition builder, string builderNamespace, string builderClassName, IReadOnlyList<IMemberDefinition> assemblyHooks)
    {
        // A dynamic test runs the method that the expression of its TestMethod calls on the instance of its test class T, the type argument of DynamicTest<T>.
        // The expression is built right before it is set: its parameter is created first, and then the method it calls is loaded by its token, before the methods of its arguments.
        var dynamicTests = new List<(TypeDefinition TestClass, MethodDefinition Method)>();
        var isComplete = true;
        foreach (var body in GetBuilderBodies(builder))
        {
            var hasParameter = false;
            MethodReference? calledMethod = null;
            Instruction? previous = null;
            foreach (var instruction in body.Instructions)
            {
                switch (instruction.Operand)
                {
                    case MethodReference { Name: ExpressionParameterMethodName } method when IsCall(instruction) && method.DeclaringType.FullName == ExpressionTypeFullName:
                        hasParameter = true;
                        break;
                    case MethodReference method when instruction.OpCode == OpCodes.Ldtoken && hasParameter && calledMethod == null:
                        calledMethod = method;
                        break;
                    case MethodReference { Name: TestMethodSetterName, DeclaringType: GenericInstanceType { GenericArguments: [var testClassReference] } dynamicTestType } when IsCall(instruction) && IsTUnitType(dynamicTestType, DynamicTestTypeName):
                        var testClass = TryResolve(testClassReference);
                        var testMethod = calledMethod is { HasThis: true } ? TryResolve(calledMethod) : null;
                        if (previous?.Operand is MethodReference { Name: ExpressionLambdaMethodName } lambda
                            && lambda.DeclaringType.FullName == ExpressionTypeFullName
                            && testClass != null
                            && testMethod is { IsConstructor: false, IsSpecialName: false }
                            && GetHierarchy(testClass).Any(x => IsSameType(x, testMethod.DeclaringType)))
                        {
                            dynamicTests.Add((testClass, testMethod));
                        }
                        else
                        {
                            isComplete = false;
                        }

                        hasParameter = false;
                        calledMethod = null;
                        break;
                    case MemberReference member when instruction.OpCode != OpCodes.Ldtoken && CanAddTests(member) && !IsCompilerGenerated(member) && !IsFrameworkAssembly(GetAssemblyName(member.DeclaringType)):
                        // Code of the code base that the builder uses, such as a method it gives its context, a factory of tests or a field that holds an expression, can add tests that are not found here.
                        // What the expressions of the tests use is loaded by its token, and is not counted.
                        isComplete = false;
                        break;
                }

                previous = instruction;
            }
        }

        foreach (var (testClass, method) in dynamicTests.DistinctBy(x => (x.TestClass, x.Method)))
        {
            // A change of the builder or of its class can change what the test is run with. A test class of another project is that of its assembly in the filter, and the test project still runs it.
            var @namespace = GetNamespace(testClass);
            var className = GetClassName(testClass);
            var testClassAssemblyName = testClass.Module.Assembly.Name.Name;
            var dependencies = GetClassDependencies(testClass).Concat(GetClassDependencies(builderClass)).Concat(assemblyHooks).Append(builder).Distinct().ToImmutableArray();
            string[] values = testClassAssemblyName == assembly.Name.Name
                ? [testClassAssemblyName, @namespace, className, method.Name]
                : [testClassAssemblyName, @namespace, className, method.Name, assembly.Name.Name];
            yield return new AssemblyEntryPoint(GetName(@namespace, className, method.Name), [.. values], method, dependencies);
        }

        if (!isComplete || dynamicTests.Count == 0)
        {
            // Tests of the builder that are not found could be any tests the test project runs, so the builder stands for all of them.
            var dependencies = GetClassDependencies(builderClass).Concat(assemblyHooks).Distinct().ToImmutableArray();
            yield return new AssemblyEntryPoint(
                GetName(builderNamespace, builderClassName, builder.Name),
                [TUnitTreeNodeFilter.Any, string.Empty, TUnitTreeNodeFilter.Any, TUnitTreeNodeFilter.Any, assembly.Name.Name],
                builder,
                dependencies);
        }
    }

    private static bool IsCall(Instruction instruction)
    {
        return instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt || instruction.OpCode == OpCodes.Newobj;
    }

    private static bool CanAddTests(MemberReference member)
    {
        // A member can add tests when it is given the context of the builder or gives a test, an expression or the context, also in a delegate, an array or a collection.
        return member switch
        {
            MethodReference method => InvolvesTests(method.ReturnType) || method.Parameters.Any(x => InvolvesTests(x.ParameterType)),
            FieldReference field => InvolvesTests(field.FieldType),
            _ => false,
        };
    }

    private static bool InvolvesTests(TypeReference type)
    {
        return type switch
        {
            GenericInstanceType genericType => InvolvesTests(genericType.ElementType) || genericType.GenericArguments.Any(InvolvesTests),
            TypeSpecification typeSpecification => InvolvesTests(typeSpecification.ElementType),
            _ => (type.Namespace == CoreNamespace && GetName(type).Contains(DynamicTestTypeName, StringComparison.Ordinal)) || type.Namespace == ExpressionNamespace,
        };
    }

    private static bool IsFrameworkAssembly(string assemblyName)
    {
        return FrameworkAssemblyNames.Any(x => assemblyName == x || assemblyName.StartsWith(x + '.', StringComparison.Ordinal));
    }

    private static string GetAssemblyName(TypeReference type)
    {
        return type.Scope switch
        {
            ModuleDefinition module => module.Assembly.Name.Name,
            AssemblyNameReference assemblyName => assemblyName.Name,
            var scope => scope?.Name ?? string.Empty,
        };
    }

    private static bool IsCompilerGenerated(MemberReference member)
    {
        // The compiler names the methods of lambdas and local functions, the fields of their closures, and the types that hold them, with names that C# cannot declare.
        if (member.Name.StartsWith(CompilerGeneratedNamePrefix))
        {
            return true;
        }

        for (var type = member.DeclaringType; type != null; type = type.DeclaringType)
        {
            if (type.Name.StartsWith(CompilerGeneratedNamePrefix))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<MethodBody> GetBuilderBodies(MethodDefinition builder)
    {
        // The code of the builder is also in the methods of its lambdas and local functions, and in those of the state machines of async and iterator methods.
        var methods = new Stack<MethodDefinition>([builder]);
        var visited = new HashSet<MethodDefinition>();
        while (methods.Count > 0)
        {
            var method = methods.Pop();
            if (!visited.Add(method))
            {
                continue;
            }

            foreach (var stateMachine in GetStateMachines(method))
            {
                methods.Push(stateMachine);
            }

            if (!method.HasBody)
            {
                continue;
            }

            yield return method.Body;
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is MethodReference reference && IsCompilerGenerated(reference) && IsDeclaredIn(reference, builder.DeclaringType) && TryResolve(reference) is { } generatedMethod)
                {
                    methods.Push(generatedMethod);
                }
            }
        }
    }

    private static IEnumerable<MethodDefinition> GetStateMachines(MethodDefinition method)
    {
        foreach (var attribute in method.CustomAttributes)
        {
            if (attribute.AttributeType.Namespace == CompilerServicesNamespace
                && attribute.AttributeType.Name is AsyncStateMachineAttributeName or IteratorStateMachineAttributeName
                && attribute.ConstructorArguments is [{ Value: TypeReference stateMachineReference }]
                && TryResolve(stateMachineReference)?.Methods.FirstOrDefault(x => x.Name == MoveNextMethodName) is { } moveNext)
            {
                yield return moveNext;
            }
        }
    }

    private static bool IsDeclaredIn(MethodReference method, TypeDefinition type)
    {
        for (var current = method.DeclaringType; current != null; current = current.DeclaringType)
        {
            if (current.FullName == type.FullName && current.Scope.Name == type.Scope.Name)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSameType(TypeDefinition type, TypeDefinition otherType)
    {
        return type == otherType || (type.FullName == otherType.FullName && type.Module.Assembly.Name.Name == otherType.Module.Assembly.Name.Name);
    }

    private static MethodDefinition? TryResolve(MethodReference method)
    {
        try
        {
            return method as MethodDefinition ?? method.Resolve();
        }
        catch (Exception exception) when (exception is AssemblyResolutionException or IOException or BadImageFormatException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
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
