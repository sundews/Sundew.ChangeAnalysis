// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SymbolTable.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

/// <summary>
/// Maps the symbols that a project declares or depends on to the nodes of its dependencies.
/// A node is a member, a type or an assembly that is declared by the code base. It can be used by several threads.
/// </summary>
internal sealed class SymbolTable
{
    /// <summary>
    /// The node of a symbol that is not part of the dependencies.
    /// </summary>
    public const int NoNode = -1;

    private static readonly SymbolDisplayFormat NameFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeExplicitInterface,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private readonly HashSet<string> assemblyNames;
    private readonly ConcurrentDictionary<ISymbol, int> nodesBySymbol = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<SymbolId, int> nodesById = new();
    private readonly List<(SymbolId Id, ISymbol Symbol)> nodes = new();
    private readonly HashSet<int> declaredNodes = new();
    private readonly object nodesLock = new();

    public SymbolTable(IEnumerable<string> codeBaseAssemblyNames)
    {
        this.assemblyNames = new HashSet<string>(codeBaseAssemblyNames, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets the number of nodes.
    /// </summary>
    public int Count
    {
        get
        {
            lock (this.nodesLock)
            {
                return this.nodes.Count;
            }
        }
    }

    /// <summary>
    /// Gets the name of the specified symbol as it is written in C#.
    /// </summary>
    /// <param name="symbol">The symbol of a node.</param>
    /// <returns>The name, including the namespace, the containing types and the parameter types.</returns>
    public static string GetName(ISymbol symbol)
    {
        return symbol is IAssemblySymbol ? symbol.Name : symbol.ToDisplayString(NameFormat);
    }

    /// <summary>
    /// Gets the kind of the specified symbol.
    /// </summary>
    /// <param name="symbol">The symbol of a node.</param>
    /// <returns>The kind.</returns>
    public static CodeSymbolKind GetKind(ISymbol symbol)
    {
        return symbol switch
        {
            IAssemblySymbol => CodeSymbolKind.Assembly,
            INamedTypeSymbol => CodeSymbolKind.Type,
            IPropertySymbol => CodeSymbolKind.Property,
            IFieldSymbol => CodeSymbolKind.Field,
            IEventSymbol => CodeSymbolKind.Event,
            _ => CodeSymbolKind.Method,
        };
    }

    /// <summary>
    /// Gets a value indicating whether the specified assembly is one of the code base.
    /// </summary>
    /// <param name="assemblySymbol">The assembly symbol.</param>
    /// <returns><c>true</c>, if the code base declares the assembly, otherwise <c>false</c>.</returns>
    public bool IsDeclaredByCodeBase(IAssemblySymbol? assemblySymbol)
    {
        return assemblySymbol != null && this.assemblyNames.Contains(assemblySymbol.Name);
    }

    /// <summary>
    /// Gets the node of the specified symbol.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The node, or <see cref="NoNode"/> when the symbol is not declared by the code base or is local to a member.</returns>
    public int GetNode(ISymbol? symbol)
    {
        if (symbol == null)
        {
            return NoNode;
        }

        if (this.nodesBySymbol.TryGetValue(symbol, out var node))
        {
            return node;
        }

        node = this.CreateNode(Normalize(symbol));
        this.nodesBySymbol.TryAdd(symbol, node);
        return node;
    }

    /// <summary>
    /// Gets the id and the symbol of the specified node.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The id and the symbol.</returns>
    public (SymbolId Id, ISymbol Symbol) Get(int node)
    {
        lock (this.nodesLock)
        {
            return this.nodes[node];
        }
    }

    /// <summary>
    /// Records that the sources of the project declare the symbol of the specified node.
    /// </summary>
    /// <param name="node">The node.</param>
    public void MarkDeclared(int node)
    {
        lock (this.nodesLock)
        {
            this.declaredNodes.Add(node);
        }
    }

    /// <summary>
    /// Gets a value indicating whether the sources of the project declare the symbol of the specified node.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c>, if the symbol has a declaration, otherwise <c>false</c>.</returns>
    public bool IsDeclared(int node)
    {
        lock (this.nodesLock)
        {
            return this.declaredNodes.Contains(node);
        }
    }

    /// <summary>
    /// Gets the symbol that stands for the specified symbol in the dependencies.
    /// What is local to a member has no symbol of its own, and what the compiler declares for a type is the type.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The symbol that is a node, or <c>null</c> when there is none.</returns>
    private static ISymbol? Normalize(ISymbol symbol)
    {
        switch (symbol)
        {
            case IAssemblySymbol:
                return symbol;
            case IAliasSymbol aliasSymbol:
                return Normalize(aliasSymbol.Target);
            case IArrayTypeSymbol arrayTypeSymbol:
                return Normalize(arrayTypeSymbol.ElementType);
            case IPointerTypeSymbol pointerTypeSymbol:
                return Normalize(pointerTypeSymbol.PointedAtType);
            case INamedTypeSymbol namedTypeSymbol:
                return namedTypeSymbol.IsAnonymousType || namedTypeSymbol.IsTupleType || namedTypeSymbol.TypeKind == TypeKind.Error ? null : namedTypeSymbol.OriginalDefinition;
            case IMethodSymbol methodSymbol:
                return NormalizeMethod(methodSymbol);
            case IPropertySymbol propertySymbol:
                return NormalizeMember(propertySymbol.OriginalDefinition);
            case IEventSymbol eventSymbol:
                return NormalizeMember(eventSymbol.OriginalDefinition);
            case IFieldSymbol fieldSymbol:
                if (fieldSymbol.AssociatedSymbol != null)
                {
                    return Normalize(fieldSymbol.AssociatedSymbol);
                }

                return NormalizeMember(fieldSymbol.OriginalDefinition);
            default:
                return null;
        }
    }

    private static ISymbol? NormalizeMethod(IMethodSymbol methodSymbol)
    {
        var method = (methodSymbol.ReducedFrom ?? methodSymbol).OriginalDefinition;
        switch (method.MethodKind)
        {
            case MethodKind.PropertyGet:
            case MethodKind.PropertySet:
            case MethodKind.EventAdd:
            case MethodKind.EventRemove:
            case MethodKind.EventRaise:
                return method.AssociatedSymbol == null ? null : Normalize(method.AssociatedSymbol);
            case MethodKind.DelegateInvoke:
                return Normalize(method.ContainingType);
            case MethodKind.AnonymousFunction:
            case MethodKind.LocalFunction:
            case MethodKind.BuiltinOperator:
            case MethodKind.FunctionPointerSignature:
                return null;
            default:
                // The entry point of top level statements is declared by the compiler, but the statements are its body.
                return method.IsImplicitlyDeclared && method.Name == WellKnownMemberNames.TopLevelStatementsEntryPointMethodName ? method : NormalizeMember(method);
        }
    }

    private static ISymbol? NormalizeMember(ISymbol member)
    {
        if (member.ContainingType == null)
        {
            return null;
        }

        if (member.ContainingType.IsAnonymousType || member.ContainingType.IsTupleType)
        {
            return null;
        }

        // A member that the compiler declares, such as the default constructor or the members of a record, changes when the declaration of its type does.
        return member.IsImplicitlyDeclared ? Normalize(member.ContainingType) : member;
    }

    private int CreateNode(ISymbol? symbol)
    {
        if (symbol == null)
        {
            return NoNode;
        }

        if (!this.IsDeclaredByCodeBase(symbol as IAssemblySymbol ?? symbol.ContainingAssembly) || !SymbolId.TryCreate(symbol, out var symbolId))
        {
            return NoNode;
        }

        lock (this.nodesLock)
        {
            if (this.nodesById.TryGetValue(symbolId, out var node))
            {
                return node;
            }

            node = this.nodes.Count;
            this.nodes.Add((symbolId, symbol));
            this.nodesById.Add(symbolId, node);
            return node;
        }
    }
}
