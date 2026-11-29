// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ReferenceCollector.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Indexing;

using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

/// <summary>
/// Collects the nodes that a piece of syntax references: what it names, and what the compiler calls on its behalf,
/// such as conversion operators, the methods behind <c>foreach</c>, <c>await</c>, <c>using</c> and deconstruction, and the methods of collection initializers.
/// </summary>
internal sealed class ReferenceCollector
{
    private const string AddName = "Add";
    private const string DisposeName = "Dispose";
    private const string DisposeAsyncName = "DisposeAsync";
    private const string DisposableName = "IDisposable";
    private const string AsyncDisposableName = "IAsyncDisposable";
    private const string SystemNamespace = "System";

    private readonly SemanticModel semanticModel;
    private readonly SymbolTable symbolTable;
    private readonly CancellationToken cancellationToken;

    public ReferenceCollector(SemanticModel semanticModel, SymbolTable symbolTable, CancellationToken cancellationToken)
    {
        this.semanticModel = semanticModel;
        this.symbolTable = symbolTable;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>
    /// Collects the nodes that the specified syntax node and its descendants reference.
    /// </summary>
    /// <param name="syntaxNode">The syntax node.</param>
    /// <param name="references">The set the referenced nodes are added to.</param>
    public void Collect(SyntaxNode syntaxNode, HashSet<int> references)
    {
        // Documentation comments are trivia, so what they refer to is not collected.
        foreach (var node in syntaxNode.DescendantNodesAndSelf())
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            this.CollectNamed(node, references);
            if (node is ExpressionSyntax or PatternSyntax)
            {
                this.CollectOperations(node, references);
            }
        }
    }

    private static bool IsSystemType(INamedTypeSymbol type, string name)
    {
        return type.Name == name && type.ContainingNamespace is { Name: SystemNamespace, ContainingNamespace.IsGlobalNamespace: true };
    }

    private void CollectNamed(SyntaxNode node, HashSet<int> references)
    {
        switch (node)
        {
            case SimpleNameSyntax:
            case ConstructorInitializerSyntax:
            case PrimaryConstructorBaseTypeSyntax:
            case AttributeSyntax:
            case SelectOrGroupClauseSyntax:
            case OrderingSyntax:
                this.Add(this.semanticModel.GetSymbolInfo(node, this.cancellationToken), references);
                break;
            case QueryClauseSyntax queryClause:
                var queryClauseInfo = this.semanticModel.GetQueryClauseInfo(queryClause, this.cancellationToken);
                this.Add(queryClauseInfo.CastInfo, references);
                this.Add(queryClauseInfo.OperationInfo, references);
                break;
            case CommonForEachStatementSyntax forEachStatement:
                var forEachStatementInfo = this.semanticModel.GetForEachStatementInfo(forEachStatement);
                this.Add(forEachStatementInfo.GetEnumeratorMethod, references);
                this.Add(forEachStatementInfo.MoveNextMethod, references);
                this.Add(forEachStatementInfo.CurrentProperty, references);
                this.Add(forEachStatementInfo.DisposeMethod, references);
                this.Add(forEachStatementInfo.ElementConversion.MethodSymbol, references);
                this.Add(forEachStatementInfo.CurrentConversion.MethodSymbol, references);
                if (forEachStatement is ForEachVariableStatementSyntax forEachVariableStatement)
                {
                    this.Add(this.semanticModel.GetDeconstructionInfo(forEachVariableStatement), references);
                }

                break;
            case AwaitExpressionSyntax awaitExpression:
                var awaitExpressionInfo = this.semanticModel.GetAwaitExpressionInfo(awaitExpression);
                this.Add(awaitExpressionInfo.GetAwaiterMethod, references);
                this.Add(awaitExpressionInfo.IsCompletedProperty, references);
                this.Add(awaitExpressionInfo.GetResultMethod, references);
                break;
            case AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } assignmentExpression when assignmentExpression.IsKind(SyntaxKind.SimpleAssignmentExpression):
                this.Add(this.semanticModel.GetDeconstructionInfo(assignmentExpression), references);
                break;
            case UsingStatementSyntax usingStatement:
                var isAsynchronous = !usingStatement.AwaitKeyword.IsKind(SyntaxKind.None);
                if (usingStatement.Expression != null)
                {
                    this.AddDispose(this.semanticModel.GetTypeInfo(usingStatement.Expression, this.cancellationToken).Type, isAsynchronous, references);
                }

                if (usingStatement.Declaration != null)
                {
                    this.AddDispose(this.semanticModel.GetTypeInfo(usingStatement.Declaration.Type, this.cancellationToken).Type, isAsynchronous, references);
                }

                break;
            case LocalDeclarationStatementSyntax localDeclarationStatement when !localDeclarationStatement.UsingKeyword.IsKind(SyntaxKind.None):
                this.AddDispose(
                    this.semanticModel.GetTypeInfo(localDeclarationStatement.Declaration.Type, this.cancellationToken).Type,
                    !localDeclarationStatement.AwaitKeyword.IsKind(SyntaxKind.None),
                    references);
                break;
        }
    }

    private void CollectOperations(SyntaxNode node, HashSet<int> references)
    {
        // What the compiler does to an expression, such as converting it or adding it to a collection, are operations of their own without syntax of their own.
        // They are the implicit parents of the operation of the expression.
        var operation = this.semanticModel.GetOperation(node, this.cancellationToken);
        while (operation != null)
        {
            this.Collect(operation, references);
            operation = operation.Parent is { IsImplicit: true } parent ? parent : null;
        }
    }

    private void Collect(IOperation operation, HashSet<int> references)
    {
        switch (operation)
        {
            case IInvocationOperation invocation:
                this.Add(invocation.TargetMethod, references);
                break;
            case IObjectCreationOperation objectCreation:
                this.Add(objectCreation.Constructor, references);
                break;
            case IMemberReferenceOperation memberReference:
                this.Add(memberReference.Member, references);
                break;
            case IConversionOperation conversion:
                this.Add(conversion.OperatorMethod, references);
                break;
            case IBinaryOperation binary:
                this.Add(binary.OperatorMethod, references);
                break;
            case IUnaryOperation unary:
                this.Add(unary.OperatorMethod, references);
                break;
            case ICompoundAssignmentOperation compoundAssignment:
                this.Add(compoundAssignment.OperatorMethod, references);
                this.Add(compoundAssignment.InConversion.MethodSymbol, references);
                this.Add(compoundAssignment.OutConversion.MethodSymbol, references);
                break;
            case IIncrementOrDecrementOperation incrementOrDecrement:
                this.Add(incrementOrDecrement.OperatorMethod, references);
                break;
            case ICoalesceOperation coalesce:
                this.Add(coalesce.ValueConversion.MethodSymbol, references);
                break;
            case IRecursivePatternOperation recursivePattern:
                this.Add(recursivePattern.DeconstructSymbol, references);
                break;
            case ICollectionExpressionOperation collectionExpression:
                this.Add(collectionExpression.ConstructMethod, references);
                this.AddElementMethods(collectionExpression, references);
                break;
            case ISpreadOperation spread:
                this.Add(spread.ElementConversion.MethodSymbol, references);
                break;
            case IImplicitIndexerReferenceOperation implicitIndexerReference:
                this.Add(implicitIndexerReference.LengthSymbol, references);
                this.Add(implicitIndexerReference.IndexerSymbol, references);
                break;
            case IWithOperation withOperation:
                this.Add(withOperation.CloneMethod, references);
                break;
            case IRangeOperation range:
                this.Add(range.Method, references);
                break;
            case ITypeOfOperation typeOf:
                this.Add(typeOf.TypeOperand, references);
                break;
        }
    }

    private void AddElementMethods(ICollectionExpressionOperation collectionExpression, HashSet<int> references)
    {
        // A collection that is created by its constructor gets each element by a method that the expression does not name, and which the operation does not tell.
        // So it is taken to be any of the methods of that name that takes an element.
        if (collectionExpression.ConstructMethod is not { MethodKind: MethodKind.Constructor } || collectionExpression.Type is not INamedTypeSymbol collectionType)
        {
            return;
        }

        for (var type = collectionType; type != null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers(AddName))
            {
                if (member is IMethodSymbol { IsStatic: false, Parameters.Length: 1 })
                {
                    this.Add(member, references);
                }
            }
        }
    }

    private void AddDispose(ITypeSymbol? type, bool isAsynchronous, HashSet<int> references)
    {
        if (type is not INamedTypeSymbol namedType)
        {
            return;
        }

        // A using statement disposes through the interface, or for a ref struct through the method of that name.
        var name = isAsynchronous ? DisposeAsyncName : DisposeName;
        foreach (var @interface in namedType.AllInterfaces)
        {
            if (!IsSystemType(@interface, isAsynchronous ? AsyncDisposableName : DisposableName))
            {
                continue;
            }

            foreach (var member in @interface.GetMembers(name))
            {
                this.Add(namedType.TypeKind == TypeKind.Interface ? member : namedType.FindImplementationForInterfaceMember(member), references);
            }
        }

        foreach (var member in namedType.GetMembers(name))
        {
            if (member is IMethodSymbol { Parameters.Length: 0 })
            {
                this.Add(member, references);
            }
        }
    }

    private void Add(DeconstructionInfo deconstructionInfo, HashSet<int> references)
    {
        this.Add(deconstructionInfo.Method, references);
        this.Add(deconstructionInfo.Conversion?.MethodSymbol, references);
        foreach (var nested in deconstructionInfo.Nested)
        {
            this.Add(nested, references);
        }
    }

    private void Add(SymbolInfo symbolInfo, HashSet<int> references)
    {
        if (symbolInfo.Symbol != null)
        {
            this.Add(symbolInfo.Symbol, references);
            return;
        }

        // Without a single symbol the candidates are what the syntax may refer to, such as the overloads of a method that nameof names.
        foreach (var candidateSymbol in symbolInfo.CandidateSymbols)
        {
            this.Add(candidateSymbol, references);
        }
    }

    private void Add(ISymbol? symbol, HashSet<int> references)
    {
        if (symbol == null)
        {
            return;
        }

        var node = this.symbolTable.GetNode(symbol);
        if (node != SymbolTable.NoNode)
        {
            references.Add(node);
        }

        // Creating an object references its type, also where the type is not named, as for an attribute and a target-typed new.
        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor)
        {
            var typeNode = this.symbolTable.GetNode(constructor.ContainingType);
            if (typeNode != SymbolTable.NoNode)
            {
                references.Add(typeNode);
            }
        }
    }
}
