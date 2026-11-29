// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TreeIndexer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// Finds the declarations of a syntax tree, the symbols they declare and the dependencies they have.
/// </summary>
internal sealed class TreeIndexer
{
    private const string ModuleInitializerAttributeName = "ModuleInitializerAttribute";
    private const string ModuleInitializerAttributeNamespace = "System.Runtime.CompilerServices";

    private readonly SemanticModel semanticModel;
    private readonly SymbolTable symbolTable;
    private readonly CancellationToken cancellationToken;
    private readonly ReferenceCollector referenceCollector;
    private readonly HashSet<int> references = new();
    private readonly List<IndexedDependency> dependencies = new();
    private readonly int assemblyNode;

    public TreeIndexer(SemanticModel semanticModel, SymbolTable symbolTable, CancellationToken cancellationToken)
    {
        this.semanticModel = semanticModel;
        this.symbolTable = symbolTable;
        this.cancellationToken = cancellationToken;
        this.referenceCollector = new ReferenceCollector(semanticModel, symbolTable, cancellationToken);
        this.assemblyNode = symbolTable.GetNode(semanticModel.Compilation.Assembly);
    }

    /// <summary>
    /// Indexes the specified compilation unit.
    /// </summary>
    /// <param name="compilationUnit">The compilation unit.</param>
    /// <returns>The declarations of the compilation unit and their dependencies.</returns>
    public TreeIndex Index(CompilationUnitSyntax compilationUnit)
    {
        var units = DeclarationUnits.Get(compilationUnit);
        var hashes = DeclarationUnits.GetHashes(units);
        var declarations = new List<IndexedDeclaration>();
        var positions = new Dictionary<string, int>();
        foreach (var unit in units)
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            if (unit.Kind == DeclarationKind.UsingDirectives)
            {
                // The using directives of a file declare no symbol, so the index has no declaration for them.
                continue;
            }

            var symbol = unit.GetSymbol(this.semanticModel, this.cancellationToken);
            var node = this.symbolTable.GetNode(symbol);
            if (node != SymbolTable.NoNode)
            {
                this.symbolTable.MarkDeclared(node);
            }

            // A key can occur more than once, for a type that is declared in parts in the same file. The parts declare the same symbol.
            if (!positions.ContainsKey(unit.Key))
            {
                var container = unit.ContainerKey != null && positions.TryGetValue(unit.ContainerKey, out var containerPosition) ? containerPosition : ProjectIndex.None;
                positions.Add(unit.Key, declarations.Count);
                declarations.Add(new IndexedDeclaration(unit.Key, unit.Kind, unit.Name, container, node, hashes[unit.Key]));
            }

            switch (unit.Kind)
            {
                case DeclarationKind.Type:
                    this.IndexType(unit, symbol as INamedTypeSymbol, node);
                    break;
                case DeclarationKind.TopLevelStatements:
                    this.AddReferences(node, compilationUnit.Members.OfType<GlobalStatementSyntax>());
                    break;
                case DeclarationKind.AssemblyAttributes:
                    this.AddReferences(this.assemblyNode, compilationUnit.AttributeLists);
                    break;
                default:
                    if (symbol == null || node == SymbolTable.NoNode)
                    {
                        break;
                    }

                    if (unit.Node is VariableDeclaratorSyntax variableDeclarator)
                    {
                        this.IndexField(variableDeclarator, symbol, node);
                    }
                    else
                    {
                        this.IndexMember(unit.Node, symbol, node);
                    }

                    if (unit.ImplicitValue?.Source is { } valueSource)
                    {
                        // A member of an enum without a value counts on from the last member before it that has one, so it has another value when that one has.
                        this.Add(node, this.symbolTable.GetNode(this.semanticModel.GetDeclaredSymbol(valueSource, this.cancellationToken)), DependencyKind.Reference);
                    }

                    break;
            }
        }

        return new TreeIndex(declarations, this.dependencies);
    }

    private static bool IsImplementable(ISymbol interfaceMember)
    {
        if (interfaceMember.IsStatic && !interfaceMember.IsAbstract && !interfaceMember.IsVirtual)
        {
            return false;
        }

        return interfaceMember is IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.UserDefinedOperator or MethodKind.Conversion };
    }

    private static bool IsModuleInitializer(IMethodSymbol method)
    {
        return method.GetAttributes().Any(x => x.AttributeClass is { Name: ModuleInitializerAttributeName } attributeClass
                                               && attributeClass.ContainingNamespace.ToDisplayString() == ModuleInitializerAttributeNamespace);
    }

    private void IndexType(DeclarationUnit unit, INamedTypeSymbol? typeSymbol, int typeNode)
    {
        if (typeSymbol == null || typeNode == SymbolTable.NoNode)
        {
            return;
        }

        // The members are indexed on their own, so only what the type declares outside of them is left: attributes, base types, constraints and the primary constructor.
        this.AddReferences(typeNode, unit.Node is BaseTypeDeclarationSyntax ? unit.Node.ChildNodes().Where(x => x is not MemberDeclarationSyntax) : [unit.Node]);

        // What a type implements and overrides is found once, also for a type that is declared in parts: with its first part.
        var firstDeclaration = typeSymbol.DeclaringSyntaxReferences.FirstOrDefault();
        if (firstDeclaration != null && firstDeclaration.SyntaxTree == unit.Node.SyntaxTree && firstDeclaration.Span == unit.Node.Span)
        {
            this.AddTypeRelations(typeSymbol, typeNode);
        }
    }

    private void IndexMember(SyntaxNode declaration, ISymbol symbol, int node)
    {
        this.AddReferences(node, [declaration]);
        switch (symbol)
        {
            case IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor }:
                // Nothing in the code base has to call a constructor or a finalizer for it to run: it runs for whatever uses the type.
                this.Add(this.symbolTable.GetNode(symbol.ContainingType), node, DependencyKind.Member);
                break;
            case IMethodSymbol { IsStatic: true } method when declaration is MethodDeclarationSyntax { AttributeLists.Count: > 0 } && IsModuleInitializer(method):
                // A module initializer runs when the assembly is loaded.
                this.Add(this.assemblyNode, node, DependencyKind.Member);
                break;
            case IPropertySymbol { IsStatic: false } when declaration is PropertyDeclarationSyntax { Initializer: not null }:
                // The initializer of an instance property runs when an instance is created, like a constructor.
                this.Add(this.symbolTable.GetNode(symbol.ContainingType), node, DependencyKind.Member);
                break;
        }
    }

    private void IndexField(VariableDeclaratorSyntax variableDeclarator, ISymbol symbol, int node)
    {
        if (variableDeclarator.Parent?.Parent is not BaseFieldDeclarationSyntax fieldDeclaration)
        {
            return;
        }

        // The fields of a declaration share its attributes and its type.
        this.AddReferences(node, fieldDeclaration.AttributeLists.Concat<SyntaxNode>([fieldDeclaration.Declaration.Type, variableDeclarator]));
        if (!symbol.IsStatic && variableDeclarator.Initializer != null)
        {
            // The initializer of an instance field runs when an instance is created, like a constructor.
            this.Add(this.symbolTable.GetNode(symbol.ContainingType), node, DependencyKind.Member);
        }
    }

    private void AddTypeRelations(INamedTypeSymbol type, int typeNode)
    {
        if (type.TypeKind is TypeKind.Class or TypeKind.Struct)
        {
            foreach (var @interface in type.AllInterfaces)
            {
                foreach (var interfaceMember in @interface.GetMembers())
                {
                    if (IsImplementable(interfaceMember))
                    {
                        this.AddImplementation(typeNode, interfaceMember, type.FindImplementationForInterfaceMember(interfaceMember));
                    }
                }
            }
        }

        foreach (var member in type.GetMembers())
        {
            switch (member)
            {
                case IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation or MethodKind.UserDefinedOperator or MethodKind.Conversion } method:
                    this.AddImplementation(typeNode, method.OverriddenMethod, method);
                    foreach (var interfaceMember in method.ExplicitInterfaceImplementations)
                    {
                        this.AddImplementation(typeNode, interfaceMember, method);
                    }

                    break;
                case IPropertySymbol property:
                    this.AddImplementation(typeNode, property.OverriddenProperty, property);
                    foreach (var interfaceMember in property.ExplicitInterfaceImplementations)
                    {
                        this.AddImplementation(typeNode, interfaceMember, property);
                    }

                    break;
                case IEventSymbol @event:
                    this.AddImplementation(typeNode, @event.OverriddenEvent, @event);
                    foreach (var interfaceMember in @event.ExplicitInterfaceImplementations)
                    {
                        this.AddImplementation(typeNode, interfaceMember, @event);
                    }

                    break;
            }
        }
    }

    private void AddImplementation(int typeNode, ISymbol? abstraction, ISymbol? implementation)
    {
        if (abstraction == null || implementation == null)
        {
            return;
        }

        var implementationNode = this.symbolTable.GetNode(implementation);
        if (implementationNode == SymbolTable.NoNode)
        {
            return;
        }

        var abstractionNode = this.symbolTable.GetNode(abstraction);
        if (abstractionNode != SymbolTable.NoNode)
        {
            // Code that uses the abstraction may run the implementation, so what impacts the implementation impacts the abstraction.
            this.Add(abstractionNode, implementationNode, DependencyKind.Implementation);
            return;
        }

        // The abstraction is declared outside of the code base, so the code that uses it cannot be seen: a framework may call Dispose, ToString or Equals.
        // Whatever uses the type may cause that, so the type depends on the implementation.
        this.Add(typeNode, implementationNode, DependencyKind.Member);
    }

    private void AddReferences(int dependent, IEnumerable<SyntaxNode> syntaxNodes)
    {
        if (dependent == SymbolTable.NoNode)
        {
            return;
        }

        this.references.Clear();
        foreach (var syntaxNode in syntaxNodes)
        {
            this.referenceCollector.Collect(syntaxNode, this.references);
        }

        foreach (var reference in this.references)
        {
            this.Add(dependent, reference, DependencyKind.Reference);
        }
    }

    private void Add(int dependent, int dependsOn, DependencyKind kind)
    {
        if (dependent != SymbolTable.NoNode && dependsOn != SymbolTable.NoNode && dependent != dependsOn)
        {
            this.dependencies.Add(new IndexedDependency(dependent, dependsOn, kind));
        }
    }
}
