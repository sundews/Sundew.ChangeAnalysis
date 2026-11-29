// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// Finds the methods that have the EntryPoint attribute, which stands in for a test framework,
/// so that the tests of the analysis do not depend on a particular one.
/// </summary>
internal sealed class TestEntryPointProvider : IEntryPointProvider
{
    private const string EntryPointAttributeName = "EntryPointAttribute";

    private readonly bool dependsOnContainingType;

    /// <summary>
    /// Initializes a new instance of the <see cref="TestEntryPointProvider"/> class.
    /// </summary>
    /// <param name="dependsOnContainingType">A value indicating whether an entry point depends on the type that declares it, as a test does on the class a test framework creates for it.</param>
    public TestEntryPointProvider(bool dependsOnContainingType = false)
    {
        this.dependsOnContainingType = dependsOnContainingType;
    }

    public string Kind => "Test";

    public ImmutableArray<string> GetValues(EntryPoint entryPoint)
    {
        return ImmutableArray<string>.Empty;
    }

    public EntryPoint? Create(SymbolId symbol, string name, ImmutableArray<string> values)
    {
        return new TestEntryPoint(symbol, name);
    }

    public IEnumerable<EntryPointDeclaration> GetEntryPoints(CodeProject project, CancellationToken cancellationToken)
    {
        foreach (var type in GetTypes(project.Compilation.Assembly.GlobalNamespace))
        {
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.GetAttributes().Any(x => x.AttributeClass?.Name == EntryPointAttributeName) && SymbolId.TryCreate(method, out var symbolId))
                {
                    yield return new EntryPointDeclaration(
                        new TestEntryPoint(symbolId, $"{type.Name}.{method.Name}"),
                        method,
                        this.dependsOnContainingType ? ImmutableArray.Create<ISymbol>(type) : ImmutableArray<ISymbol>.Empty);
                }
            }
        }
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
}
