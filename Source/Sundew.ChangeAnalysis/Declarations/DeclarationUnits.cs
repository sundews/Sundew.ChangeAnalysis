// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationUnits.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Splits a file into its declaration units: the pieces that a change of the file is attributed to.
/// </summary>
public static class DeclarationUnits
{
    private const string Separator = "|";
    private const string UsingDirectivesKey = "U:";
    private const string AssemblyAttributesKey = "A:";
    private const string TopLevelStatementsKey = "G:";
    private const string ConstructorName = ".ctor";
    private const string StaticConstructorName = ".cctor";
    private const string FinalizerName = "Finalize";
    private const string IndexerName = "this[]";
    private const string ExtensionName = "extension";
    private const string ConstraintsPrefix = " where ";

    /// <summary>
    /// Gets the declaration units of the specified compilation unit in the order they are declared.
    /// The using directives of the file, when it has any, are one unit, which comes first.
    /// </summary>
    /// <param name="compilationUnit">The compilation unit.</param>
    /// <returns>The declaration units.</returns>
    public static IReadOnlyList<DeclarationUnit> Get(CompilationUnitSyntax compilationUnit)
    {
        var units = new List<DeclarationUnit>();
        if (GetDirectives(compilationUnit).Any())
        {
            units.Add(new DeclarationUnit(UsingDirectivesKey, DeclarationKind.UsingDirectives, string.Empty, null, null, null, false, false, compilationUnit));
        }

        if (compilationUnit.AttributeLists.Count > 0)
        {
            units.Add(new DeclarationUnit(AssemblyAttributesKey, DeclarationKind.AssemblyAttributes, string.Empty, null, null, null, false, false, compilationUnit));
        }

        if (compilationUnit.Members.Any(x => x is GlobalStatementSyntax))
        {
            units.Add(new DeclarationUnit(TopLevelStatementsKey, DeclarationKind.TopLevelStatements, string.Empty, null, null, null, false, false, compilationUnit));
        }

        AddMembers(units, compilationUnit.Members, new Scope(string.Empty, null, null, string.Empty, false));
        return units;
    }

    /// <summary>
    /// Gets a hash of the tokens of the declarations of each key.
    /// A key can occur more than once, for a type that is declared in parts in the same file: the tokens of its parts are hashed together.
    /// The hash of a member of an enum without a value also has what its value is computed from, which is not among its tokens, see <see cref="ImplicitEnumValue"/>.
    /// </summary>
    /// <param name="units">The declaration units of a file.</param>
    /// <returns>The hashes by key.</returns>
    public static IReadOnlyDictionary<string, ulong> GetHashes(IEnumerable<DeclarationUnit> units)
    {
        var hashes = new Dictionary<string, ulong>();
        foreach (var unit in units)
        {
            if (!hashes.TryGetValue(unit.Key, out var hash))
            {
                hash = TokenHash.Seed;
            }

            foreach (var token in unit.GetTokens())
            {
                hash = TokenHash.Add(hash, token.Text);
            }

            if (unit.ImplicitValue is { } implicitValue)
            {
                hash = implicitValue.AddTo(hash);
            }

            hashes[unit.Key] = hash;
        }

        return hashes;
    }

    /// <summary>
    /// Gets the using directives and the extern aliases of the specified compilation unit and of its namespaces, in the order they are written.
    /// </summary>
    /// <param name="compilationUnit">The compilation unit.</param>
    /// <returns>The directives.</returns>
    internal static IEnumerable<SyntaxNode> GetDirectives(CompilationUnitSyntax compilationUnit)
    {
        return compilationUnit.DescendantNodes(x => x is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).Where(x => x is UsingDirectiveSyntax or ExternAliasDirectiveSyntax);
    }

    private static void AddMembers(List<DeclarationUnit> units, IEnumerable<MemberDeclarationSyntax> members, Scope scope)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax namespaceDeclaration:
                    AddMembers(units, namespaceDeclaration.Members, scope.EnterNamespace(GetText(namespaceDeclaration.Name)));
                    break;
                case BaseTypeDeclarationSyntax typeDeclaration:
                    AddType(units, typeDeclaration, scope);
                    break;
                case DelegateDeclarationSyntax delegateDeclaration:
                    var delegateName = GetTypeName(delegateDeclaration.Identifier.ValueText, delegateDeclaration.TypeParameterList);
                    units.Add(scope.CreateType(delegateName, delegateDeclaration.Modifiers, delegateDeclaration));
                    break;
                case MethodDeclarationSyntax methodDeclaration:
                    var methodName = GetExplicitInterface(methodDeclaration.ExplicitInterfaceSpecifier) + GetTypeName(methodDeclaration.Identifier.ValueText, methodDeclaration.TypeParameterList);
                    units.Add(scope.CreateMember(
                        DeclarationKind.Method,
                        $"M:{methodName}({GetParameterTypes(methodDeclaration.ParameterList)}){GetConstraints(methodDeclaration.ConstraintClauses)}",
                        methodDeclaration.Identifier.ValueText,
                        methodDeclaration.Modifiers,
                        methodDeclaration.ExplicitInterfaceSpecifier,
                        methodDeclaration));
                    break;
                case ConstructorDeclarationSyntax constructorDeclaration:
                    var constructorName = constructorDeclaration.Modifiers.Any(SyntaxKind.StaticKeyword) ? StaticConstructorName : ConstructorName;
                    units.Add(scope.CreateMember(
                        DeclarationKind.Constructor,
                        $"C:{constructorName}({GetParameterTypes(constructorDeclaration.ParameterList)})",
                        constructorName,
                        constructorDeclaration.Modifiers,
                        null,
                        constructorDeclaration));
                    break;
                case DestructorDeclarationSyntax destructorDeclaration:
                    units.Add(scope.CreateMember(DeclarationKind.Constructor, "D:", FinalizerName, destructorDeclaration.Modifiers, null, destructorDeclaration));
                    break;
                case OperatorDeclarationSyntax operatorDeclaration:
                    var operatorName = GetExplicitInterface(operatorDeclaration.ExplicitInterfaceSpecifier) + operatorDeclaration.CheckedKeyword.Text + operatorDeclaration.OperatorToken.Text;
                    units.Add(scope.CreateMember(
                        DeclarationKind.Operator,
                        $"O:{operatorName}({GetParameterTypes(operatorDeclaration.ParameterList)})",
                        operatorName,
                        operatorDeclaration.Modifiers,
                        operatorDeclaration.ExplicitInterfaceSpecifier,
                        operatorDeclaration));
                    break;
                case ConversionOperatorDeclarationSyntax conversionDeclaration:
                    var conversionName = GetExplicitInterface(conversionDeclaration.ExplicitInterfaceSpecifier)
                                         + conversionDeclaration.ImplicitOrExplicitKeyword.Text
                                         + conversionDeclaration.CheckedKeyword.Text
                                         + " "
                                         + GetText(conversionDeclaration.Type);
                    units.Add(scope.CreateMember(
                        DeclarationKind.Operator,
                        $"O:{conversionName}({GetParameterTypes(conversionDeclaration.ParameterList)})",
                        conversionName,
                        conversionDeclaration.Modifiers,
                        conversionDeclaration.ExplicitInterfaceSpecifier,
                        conversionDeclaration));
                    break;
                case PropertyDeclarationSyntax propertyDeclaration:
                    units.Add(scope.CreateMember(
                        DeclarationKind.Property,
                        $"P:{GetExplicitInterface(propertyDeclaration.ExplicitInterfaceSpecifier)}{propertyDeclaration.Identifier.ValueText}",
                        propertyDeclaration.Identifier.ValueText,
                        propertyDeclaration.Modifiers,
                        propertyDeclaration.ExplicitInterfaceSpecifier,
                        propertyDeclaration));
                    break;
                case IndexerDeclarationSyntax indexerDeclaration:
                    units.Add(scope.CreateMember(
                        DeclarationKind.Indexer,
                        $"I:{GetExplicitInterface(indexerDeclaration.ExplicitInterfaceSpecifier)}[{GetParameterTypes(indexerDeclaration.ParameterList)}]",
                        IndexerName,
                        indexerDeclaration.Modifiers,
                        indexerDeclaration.ExplicitInterfaceSpecifier,
                        indexerDeclaration));
                    break;
                case EventDeclarationSyntax eventDeclaration:
                    units.Add(scope.CreateMember(
                        DeclarationKind.Event,
                        $"E:{GetExplicitInterface(eventDeclaration.ExplicitInterfaceSpecifier)}{eventDeclaration.Identifier.ValueText}",
                        eventDeclaration.Identifier.ValueText,
                        eventDeclaration.Modifiers,
                        eventDeclaration.ExplicitInterfaceSpecifier,
                        eventDeclaration));
                    break;
                case BaseFieldDeclarationSyntax fieldDeclaration:
                    var isEvent = fieldDeclaration is EventFieldDeclarationSyntax;
                    foreach (var variable in fieldDeclaration.Declaration.Variables)
                    {
                        units.Add(scope.CreateMember(
                            isEvent ? DeclarationKind.Event : DeclarationKind.Field,
                            $"{(isEvent ? "E:" : "F:")}{variable.Identifier.ValueText}",
                            variable.Identifier.ValueText,
                            fieldDeclaration.Modifiers,
                            null,
                            variable));
                    }

                    break;
            }
        }
    }

    private static void AddType(List<DeclarationUnit> units, BaseTypeDeclarationSyntax typeDeclaration, Scope scope)
    {
        var typeParameterList = (typeDeclaration as TypeDeclarationSyntax)?.TypeParameterList;
        var isExtension = typeDeclaration.Identifier.IsKind(SyntaxKind.None);
        var name = isExtension
            ? ExtensionName + GetText(typeParameterList) + GetText((typeDeclaration as TypeDeclarationSyntax)?.ParameterList)
            : GetTypeName(typeDeclaration.Identifier.ValueText, typeParameterList);
        var unit = scope.CreateType(name, typeDeclaration.Modifiers, typeDeclaration);
        units.Add(unit);
        switch (typeDeclaration)
        {
            case TypeDeclarationSyntax declaration:
                AddMembers(units, declaration.Members, scope.EnterType(unit, declaration is InterfaceDeclarationSyntax));
                break;
            case EnumDeclarationSyntax enumDeclaration:
                var enumScope = scope.EnterType(unit, true);
                EnumMemberDeclarationSyntax? valueSource = null;
                var offset = 0;
                foreach (var enumMember in enumDeclaration.Members)
                {
                    var memberUnit = enumScope.CreateMember(DeclarationKind.EnumMember, $"F:{enumMember.Identifier.ValueText}", enumMember.Identifier.ValueText, default, null, enumMember);
                    if (enumMember.EqualsValue != null)
                    {
                        valueSource = enumMember;
                        offset = 0;
                    }
                    else
                    {
                        // A member without a value counts on from the last member before it that has one, so where it is in the enum is part of what it declares.
                        memberUnit = memberUnit with { ImplicitValue = new ImplicitEnumValue(valueSource, offset) };
                    }

                    units.Add(memberUnit);
                    offset++;
                }

                break;
        }
    }

    private static string GetTypeName(string name, TypeParameterListSyntax? typeParameterList)
    {
        return typeParameterList == null || typeParameterList.Parameters.Count == 0 ? name : $"{name}`{typeParameterList.Parameters.Count}";
    }

    private static string GetExplicitInterface(ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier)
    {
        return explicitInterfaceSpecifier == null ? string.Empty : GetText(explicitInterfaceSpecifier.Name) + ".";
    }

    private static string GetParameterTypes(BaseParameterListSyntax? parameterList)
    {
        if (parameterList == null)
        {
            return string.Empty;
        }

        // Overloads may differ in how a parameter is passed, so that is part of what tells them apart.
        return string.Join(",", parameterList.Parameters.Select(x => string.Concat(x.Modifiers.Where(IsReferenceKind).Select(modifier => modifier.Text + " ")) + GetText(x.Type)));
    }

    private static string GetConstraints(SyntaxList<TypeParameterConstraintClauseSyntax> constraintClauses)
    {
        // Overloads may differ in nothing but what their type parameters are constrained to, so that is part of what tells them apart.
        return string.Concat(constraintClauses.Select(x => $"{ConstraintsPrefix}{x.Name.Identifier.ValueText}:{string.Join(",", x.Constraints.Select(GetText))}"));
    }

    private static bool IsReferenceKind(SyntaxToken modifier)
    {
        return modifier.IsKind(SyntaxKind.RefKeyword) || modifier.IsKind(SyntaxKind.OutKeyword) || modifier.IsKind(SyntaxKind.InKeyword);
    }

    private static string GetText(SyntaxNode? node)
    {
        return node == null ? string.Empty : string.Concat(node.DescendantTokens().Select(x => x.Text));
    }

    private static bool IsPrivate(SyntaxTokenList modifiers, bool isPrivateByDefault)
    {
        var hasPrivate = false;
        var hasOther = false;
        foreach (var modifier in modifiers)
        {
            switch (modifier.Kind())
            {
                case SyntaxKind.PrivateKeyword:
                    hasPrivate = true;
                    break;
                case SyntaxKind.PublicKeyword:
                case SyntaxKind.InternalKeyword:
                case SyntaxKind.ProtectedKeyword:
                    hasOther = true;
                    break;
            }
        }

        return hasPrivate ? !hasOther : !hasOther && isPrivateByDefault;
    }

    private readonly record struct Scope(string Prefix, string? ContainerKey, string? ContainerMetadataName, string Namespace, bool IsPrivateByDefault)
    {
        public Scope EnterNamespace(string name)
        {
            return this with
            {
                Prefix = $"{this.Prefix}N:{name}{Separator}",
                Namespace = this.Namespace.Length == 0 ? name : $"{this.Namespace}.{name}",
            };
        }

        public Scope EnterType(DeclarationUnit typeUnit, bool isPublicByDefault)
        {
            return new Scope(typeUnit.Key + Separator, typeUnit.Key, typeUnit.MetadataName, this.Namespace, !isPublicByDefault);
        }

        public DeclarationUnit CreateType(string name, SyntaxTokenList modifiers, SyntaxNode node)
        {
            var metadataName = this.ContainerMetadataName != null
                ? $"{this.ContainerMetadataName}+{name}"
                : this.Namespace.Length == 0 ? name : $"{this.Namespace}.{name}";
            return new DeclarationUnit($"{this.Prefix}T:{name}", DeclarationKind.Type, name, this.ContainerKey, this.ContainerMetadataName, metadataName, IsPrivate(modifiers, this.IsPrivateByDefault), false, node);
        }

        public DeclarationUnit CreateMember(DeclarationKind kind, string segment, string name, SyntaxTokenList modifiers, ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier, SyntaxNode node)
        {
            // An explicit implementation of an interface member has no modifiers and is reached through the interface.
            var isPrivate = explicitInterfaceSpecifier == null && IsPrivate(modifiers, this.IsPrivateByDefault);
            var isConstant = kind == DeclarationKind.EnumMember || (kind == DeclarationKind.Field && modifiers.Any(SyntaxKind.ConstKeyword));
            return new DeclarationUnit(this.Prefix + segment, kind, name, this.ContainerKey, this.ContainerMetadataName, null, isPrivate, isConstant, node);
        }
    }
}
