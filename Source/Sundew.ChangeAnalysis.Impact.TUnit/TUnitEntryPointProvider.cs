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
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
    private const string DynamicTestBuilderAttributeName = "DynamicTestBuilderAttribute";
    private const string DynamicTestTypeName = "DynamicTest";
    private const string TestMethodPropertyName = "TestMethod";
    private const string ExpressionTypeName = "Expression";
    private const string ExpressionNamespace = "System.Linq.Expressions";
    private const string TestHookTypeName = "Test";
    private const string ClassHookTypeName = "Class";
    private const string AssemblyHookTypeName = "Assembly";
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
    public string Kind => TUnitKind;

    /// <summary>
    /// Gets the values that make up the specified test besides its symbol and its name.
    /// </summary>
    /// <param name="entryPoint">A test that this provider found.</param>
    /// <returns>The name of the assembly, the namespace, the name of the test class and the name of the test method, and the name of the assembly of the test project when it is another.</returns>
    public ImmutableArray<string> GetValues(EntryPoint entryPoint)
    {
        return entryPoint switch
        {
            TUnitTest { ApplicationAssemblyName: { } applicationAssemblyName } test => [test.AssemblyName, test.Namespace, test.ClassName, test.MethodName, applicationAssemblyName],
            TUnitTest test => [test.AssemblyName, test.Namespace, test.ClassName, test.MethodName],
            _ => [],
        };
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
        return values switch
        {
            [var assemblyName, var @namespace, var className, var methodName] => new TUnitTest(symbol, name, assemblyName, @namespace, className, methodName),
            [var assemblyName, var @namespace, var className, var methodName, var applicationAssemblyName] => new TUnitTest(symbol, name, assemblyName, @namespace, className, methodName) { ApplicationAssemblyName = applicationAssemblyName },
            _ => null,
        };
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
                // A dynamic test builder is no test. It adds the tests it creates, which are those of the methods that their expressions call.
                if (HasAttribute(testMethod, DynamicTestBuilderAttributeName))
                {
                    foreach (var dynamicTest in GetDynamicTests(project.Compilation, type, testMethod, @namespace, className, assemblyHooks, cancellationToken))
                    {
                        yield return dynamicTest;
                    }

                    continue;
                }

                if (!SymbolId.TryCreate(testMethod, out var symbolId))
                {
                    continue;
                }

                var name = GetName(@namespace, className, testMethod.Name);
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

    private static string GetName(string @namespace, string className, string methodName)
    {
        return @namespace.Length == 0 ? $"{className}.{methodName}" : $"{@namespace}.{className}.{methodName}";
    }

    private static IEnumerable<EntryPointDeclaration> GetDynamicTests(
        Compilation compilation,
        INamedTypeSymbol builderClass,
        IMethodSymbol builder,
        string builderNamespace,
        string builderClassName,
        IReadOnlyList<ISymbol> assemblyHooks,
        CancellationToken cancellationToken)
    {
        // A dynamic test runs the method that the expression of its TestMethod calls on the instance of its test class T, the type argument of DynamicTest<T>.
        // The code of the builder includes its lambdas and local functions.
        var dynamicTests = new List<(INamedTypeSymbol TestClass, IMethodSymbol Method)>();
        var isComplete = true;
        foreach (var syntaxReference in builder.DeclaringSyntaxReferences)
        {
            var syntax = syntaxReference.GetSyntax(cancellationToken);
            if (!compilation.ContainsSyntaxTree(syntax.SyntaxTree))
            {
                isComplete = false;
                continue;
            }

            var semanticModel = compilation.GetSemanticModel(syntax.SyntaxTree);
            foreach (var node in syntax.DescendantNodes())
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax assignment
                        when semanticModel.GetSymbolInfo(assignment.Left, cancellationToken).Symbol is IPropertySymbol { Name: TestMethodPropertyName, ContainingType: { TypeArguments: [var typeArgument] } dynamicTestType }
                             && IsTUnitType(dynamicTestType, DynamicTestTypeName):
                        // A test class that is a type parameter can be any class.
                        if (typeArgument is INamedTypeSymbol testClass && GetCalledMethod(assignment.Right, testClass, semanticModel, cancellationToken) is { } testMethod)
                        {
                            dynamicTests.Add((testClass.OriginalDefinition, testMethod));
                        }
                        else
                        {
                            isComplete = false;
                        }

                        break;
                    case IdentifierNameSyntax or GenericNameSyntax or BaseObjectCreationExpressionSyntax
                        when GetSymbol(node, semanticModel, cancellationToken) is { } symbol && IsCodeBaseMember(symbol) && CanAddTests(symbol) && !IsInExpressionTree(node, semanticModel, cancellationToken):
                        // Code of the code base that the builder uses, such as a method it gives its context, a factory of tests or a field that holds an expression, can add tests that are not found here.
                        // What the expressions of the tests use is not counted.
                        isComplete = false;
                        break;
                }
            }
        }

        foreach (var (testClass, method) in dynamicTests.DistinctBy(x => (x.TestClass.ToDisplayString(), x.Method.GetDocumentationCommentId())))
        {
            if (!SymbolId.TryCreate(method, out var symbolId))
            {
                continue;
            }

            // A change of the builder or of its class can change what the test is run with. A test class of another project is that of its assembly in the filter, and the test project still runs it.
            var @namespace = testClass.ContainingNamespace.IsGlobalNamespace ? string.Empty : testClass.ContainingNamespace.ToDisplayString();
            var className = GetClassName(testClass);
            var testClassAssemblyName = testClass.ContainingAssembly.Name;
            var dependencies = GetClassDependencies(testClass).Concat(GetClassDependencies(builderClass)).Concat(assemblyHooks).Append(builder).Distinct(SymbolEqualityComparer.Default).ToImmutableArray();
            var test = new TUnitTest(symbolId, GetName(@namespace, className, method.Name), testClassAssemblyName, @namespace, className, method.Name)
            {
                ApplicationAssemblyName = testClassAssemblyName == compilation.Assembly.Name ? null : compilation.Assembly.Name,
            };
            yield return new EntryPointDeclaration(test, method, dependencies);
        }

        if ((!isComplete || dynamicTests.Count == 0) && SymbolId.TryCreate(builder, out var builderId))
        {
            // Tests of the builder that are not found could be any tests the test project runs, so the builder stands for all of them.
            var dependencies = GetClassDependencies(builderClass).Concat(assemblyHooks).Distinct(SymbolEqualityComparer.Default).ToImmutableArray();
            var test = new TUnitTest(builderId, GetName(builderNamespace, builderClassName, builder.Name), TUnitTreeNodeFilter.Any, string.Empty, TUnitTreeNodeFilter.Any, TUnitTreeNodeFilter.Any)
            {
                ApplicationAssemblyName = compilation.Assembly.Name,
            };
            yield return new EntryPointDeclaration(test, builder, dependencies);
        }
    }

    private static ISymbol? GetSymbol(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        var symbolInfo = semanticModel.GetSymbolInfo(node, cancellationToken);
        return symbolInfo.Symbol ?? symbolInfo.CandidateSymbols.FirstOrDefault();
    }

    private static bool IsCodeBaseMember(ISymbol symbol)
    {
        // Lambdas and local functions are part of the builder, whose code is read.
        return symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: not (MethodKind.LocalFunction or MethodKind.AnonymousFunction) }
               && symbol.ContainingAssembly is { } assembly
               && !FrameworkAssemblyNames.Any(x => assembly.Name == x || assembly.Name.StartsWith(x + '.', StringComparison.Ordinal));
    }

    private static bool CanAddTests(ISymbol symbol)
    {
        // A member can add tests when it is given the context of the builder or gives a test, an expression or the context, also in a delegate, an array or a collection.
        return symbol switch
        {
            IMethodSymbol method => InvolvesTests(method.ReturnType) || method.Parameters.Any(x => InvolvesTests(x.Type)),
            IFieldSymbol field => InvolvesTests(field.Type),
            IPropertySymbol property => InvolvesTests(property.Type),
            IEventSymbol @event => InvolvesTests(@event.Type),
            _ => false,
        };
    }

    private static bool InvolvesTests(ITypeSymbol type)
    {
        return type switch
        {
            IArrayTypeSymbol arrayType => InvolvesTests(arrayType.ElementType),
            INamedTypeSymbol namedType => (namedType.Name.Contains(DynamicTestTypeName, StringComparison.Ordinal) && IsTUnitType(namedType, namedType.Name))
                                          || namedType.ContainingNamespace?.ToDisplayString() == ExpressionNamespace
                                          || namedType.TypeArguments.Any(InvolvesTests),
            _ => false,
        };
    }

    private static bool IsInExpressionTree(SyntaxNode node, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        return node.Ancestors().OfType<LambdaExpressionSyntax>().Any(x => IsExpressionTree(semanticModel.GetTypeInfo(x, cancellationToken).ConvertedType));
    }

    private static IMethodSymbol? GetCalledMethod(ExpressionSyntax expression, INamedTypeSymbol testClass, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        // The expression is a lambda that calls a method on its parameter, such as x => x.Places(1). The method of a call in its arguments is not the one that is run.
        if (Unwrap(expression) is not LambdaExpressionSyntax { ExpressionBody: { } body } lambda
            || !IsExpressionTree(semanticModel.GetTypeInfo(lambda, cancellationToken).ConvertedType)
            || GetParameterName(lambda) is not { } parameterName
            || Unwrap(body) is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } } invocation
            || receiver.Identifier.ValueText != parameterName
            || semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol { IsStatic: false, MethodKind: MethodKind.Ordinary } method)
        {
            return null;
        }

        var declaringType = method.ContainingType.OriginalDefinition;
        return GetHierarchy(testClass).Any(x => SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, declaringType)) ? method.OriginalDefinition : null;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    private static string? GetParameterName(LambdaExpressionSyntax lambda)
    {
        return lambda switch
        {
            SimpleLambdaExpressionSyntax simpleLambda => simpleLambda.Parameter.Identifier.ValueText,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [var parameter] } => parameter.Identifier.ValueText,
            _ => null,
        };
    }

    private static bool IsExpressionTree(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol { Name: ExpressionTypeName, IsGenericType: true } namedType && namedType.ContainingNamespace.ToDisplayString() == ExpressionNamespace;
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
