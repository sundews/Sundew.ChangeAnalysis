// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NamedDeclarationFinder.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System;
using System.Collections.Generic;
using System.Linq;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Finds the symbols that a declaration of a source file declares by its names: a type by its metadata name, and a member by its name in its type.
/// That is how a declaration is related to an index that was read from an assembly, which knows the symbols of the assembly, but not which declaration of a file declares which of them.
/// </summary>
internal sealed class NamedDeclarationFinder
{
    private const string TopLevelProgramName = "Program";
    private const string TopLevelEntryPointName = "<Main>$";
    private const string OperatorPrefix = "op_";
    private const string CheckedOperatorPrefix = "Checked";
    private const string CheckedKeyword = "checked";
    private const string ImplicitConversion = "implicit";
    private const string ExplicitConversion = "explicit";
    private const string GetterPrefix = "get_";
    private const string SetterPrefix = "set_";
    private const int AccessorPrefixLength = 4;
    private const string IndexerName = "this[]";
    private const char NestedTypeSeparator = '+';
    private const char NameSeparator = '.';
    private const char ConversionTypeSeparator = ' ';

    private static readonly IReadOnlyList<int> NoNodes = Array.Empty<int>();

    // The names that an assembly has for the operators, by the token they are declared with.
    private static readonly Dictionary<string, string[]> OperatorNames = new(StringComparer.Ordinal)
    {
        ["+"] = ["Addition", "UnaryPlus"],
        ["-"] = ["Subtraction", "UnaryNegation"],
        ["*"] = ["Multiply"],
        ["/"] = ["Division"],
        ["%"] = ["Modulus"],
        ["&"] = ["BitwiseAnd"],
        ["|"] = ["BitwiseOr"],
        ["^"] = ["ExclusiveOr"],
        ["<<"] = ["LeftShift"],
        [">>"] = ["RightShift"],
        [">>>"] = ["UnsignedRightShift"],
        ["=="] = ["Equality"],
        ["!="] = ["Inequality"],
        ["<"] = ["LessThan"],
        [">"] = ["GreaterThan"],
        ["<="] = ["LessThanOrEqual"],
        [">="] = ["GreaterThanOrEqual"],
        ["!"] = ["LogicalNot"],
        ["~"] = ["OnesComplement"],
        ["++"] = ["Increment"],
        ["--"] = ["Decrement"],
        ["true"] = ["True"],
        ["false"] = ["False"],
    };

    private readonly CodeBaseModel model;

    public NamedDeclarationFinder(CodeBaseModel model)
    {
        this.model = model;
    }

    /// <summary>
    /// Finds the nodes of what the specified declaration declares.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="project">The project of the file of the declaration.</param>
    /// <returns>The nodes, and whether they are what the declaration declares.
    /// When the assembly has nothing of the name of the declaration, the node is what is left of it: the type that contains it, or the project.</returns>
    public (IReadOnlyList<int> Nodes, bool IsExact) Find(SourceDeclaration declaration, MergedProject project)
    {
        var assemblyName = project.Source.AssemblyName;
        switch (declaration.Kind)
        {
            case DeclarationKind.AssemblyAttributes:
                return ([project.AssemblyNode], true);
            case DeclarationKind.TopLevelStatements:
                // The statements are the body of the entry point that the compiler declares for them.
                var program = this.model.GetDeclaredType(assemblyName, TopLevelProgramName);
                var entryPoints = program == CodeBaseModel.NoNode ? NoNodes : this.model.GetDeclaredMembers(program, TopLevelEntryPointName);
                return entryPoints.Count > 0 ? (entryPoints, true) : ([project.AssemblyNode], false);
            case DeclarationKind.Type:
                var type = this.FindDeclaredType(assemblyName, declaration.MetadataName, out var isType);
                return type == CodeBaseModel.NoNode ? (NoNodes, false) : ([type], isType);
        }

        var containerType = this.FindDeclaredType(assemblyName, declaration.ContainerMetadataName, out var isContainer);
        if (containerType == CodeBaseModel.NoNode)
        {
            return (NoNodes, false);
        }

        var members = this.model.GetDeclaredMembers(containerType).Where(x => IsDeclaredBy(declaration, this.model.GetMemberName(x))).ToList();
        if (members.Count == 0)
        {
            // The assembly has no member of that name, so what is left of the declaration is the type that contains it.
            return ([containerType], false);
        }

        return (this.SelectOverloads(declaration, members, !isContainer), true);
    }

    /// <summary>
    /// Finds the type that the sources of the specified assembly declare with the specified metadata name.
    /// A declaration can be nested in what has no type of its own in the assembly, such as an extension block: then it belongs to the type around that.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="metadataName">The metadata name of the type.</param>
    /// <param name="isExact"><c>true</c>, if the type has the metadata name, <c>false</c>, if it is a type around it.</param>
    /// <returns>The node of the type, or <see cref="CodeBaseModel.NoNode"/>.</returns>
    public int FindDeclaredType(string assemblyName, string? metadataName, out bool isExact)
    {
        isExact = true;
        var name = metadataName;
        while (!string.IsNullOrEmpty(name))
        {
            var type = this.model.GetDeclaredType(assemblyName, name);
            if (type != CodeBaseModel.NoNode)
            {
                return type;
            }

            var separatorIndex = name.LastIndexOf(NestedTypeSeparator);
            name = separatorIndex < 0 ? null : name.Substring(0, separatorIndex);
            isExact = false;
        }

        return CodeBaseModel.NoNode;
    }

    private static bool IsDeclaredBy(SourceDeclaration declaration, string memberName)
    {
        switch (declaration.Kind)
        {
            case DeclarationKind.Operator:
                return IsOperator(declaration.Name, memberName);
            case DeclarationKind.Indexer:
                return memberName == IndexerName;
            case DeclarationKind.Property when memberName.Length == declaration.Name.Length + AccessorPrefixLength
                                               && memberName.EndsWith(declaration.Name, StringComparison.Ordinal)
                                               && (memberName.StartsWith(GetterPrefix, StringComparison.Ordinal) || memberName.StartsWith(SetterPrefix, StringComparison.Ordinal)):
                // A property of an extension block is no property in an assembly: only its accessors are there, as methods.
                return true;
            default:
                // An explicit implementation of an interface member has the name of the interface in front of its own.
                return MemberSignature.IsExplicitImplementation(declaration)
                    ? memberName.Length > declaration.Name.Length && memberName.EndsWith(NameSeparator + declaration.Name, StringComparison.Ordinal)
                    : memberName == declaration.Name;
        }
    }

    private static bool IsConversionTo(SourceDeclaration declaration, string symbolId, ISet<string> valueTypeParameters)
    {
        // The conversions of a type are overloads that differ in the type they convert to as well, which a declaration has in its name.
        var typeIndex = declaration.Name.IndexOf(ConversionTypeSeparator);
        return typeIndex < 0
               || MemberSignature.GetReturnType(symbolId) is not { } returnType
               || MemberSignature.IsSameType(declaration.Name.Substring(typeIndex + 1), returnType, valueTypeParameters);
    }

    private static bool IsOperator(string declarationName, string memberName)
    {
        if (!memberName.StartsWith(OperatorPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        // The name of an operator declaration is how it is written: its token, or the kind and the type of a conversion.
        // A token stands for a unary and a binary operator, and each of them has a checked form.
        if (declarationName.Contains(ImplicitConversion, StringComparison.Ordinal))
        {
            return memberName == "op_Implicit";
        }

        if (declarationName.Contains(ExplicitConversion, StringComparison.Ordinal))
        {
            return memberName is "op_Explicit" or "op_CheckedExplicit";
        }

        var token = declarationName.Substring(declarationName.LastIndexOf(NameSeparator) + 1).Replace(CheckedKeyword, string.Empty, StringComparison.Ordinal);
        return OperatorNames.TryGetValue(token, out var operatorNames)
            ? operatorNames.Any(x => memberName == OperatorPrefix + x || memberName == OperatorPrefix + CheckedOperatorPrefix + x)
            : true;
    }

    private IReadOnlyList<int> SelectOverloads(SourceDeclaration declaration, List<int> members, bool isInExtension)
    {
        // The members of a name are told apart by their parameters, as far as a declaration and a symbol say the same about them.
        // When they do not, all the members of the name are taken to be the declared one, which selects more than it has to and misses nothing.
        if (members.Count < 2 || MemberSignature.GetParameters(declaration) is not { } parameters)
        {
            return members;
        }

        // The member of an extension block is a method in an assembly, which has the type parameters of the block as well as its own.
        var arity = MemberSignature.GetArity(declaration);
        var sameArity = members.Where(x => MemberSignature.GetArity(this.model.GetId(x).Id) is var memberArity && (memberArity == arity || (isInExtension && memberArity > arity))).ToList();
        var valueTypeParameters = MemberSignature.GetValueTypeParameters(declaration);
        var candidates = new List<(int Member, string Id, string[] Parameters)>();
        foreach (var member in sameArity.Count > 0 ? sameArity : members)
        {
            var id = this.model.GetId(member).Id;
            var memberParameters = MemberSignature.GetParameters(id);
            if (memberParameters.Length == parameters.Length)
            {
                candidates.Add((member, id, memberParameters));
            }
            else if (isInExtension && memberParameters.Length == parameters.Length + 1)
            {
                // The member of an extension block is a method in an assembly, which takes what the block extends as its first parameter.
                candidates.Add((member, id, memberParameters.Skip(1).ToArray()));
            }
        }

        if (candidates.Count == 0)
        {
            return members;
        }

        var sameTypes = candidates.Where(x => x.Parameters.Zip(parameters, (memberType, declaredType) => MemberSignature.IsSameType(declaredType, memberType, valueTypeParameters)).All(isSame => isSame)).ToList();
        if (sameTypes.Count > 0)
        {
            candidates = sameTypes;
        }

        var sameConversion = candidates.Where(x => IsConversionTo(declaration, x.Id, valueTypeParameters)).ToList();
        return (sameConversion.Count > 0 ? sameConversion : candidates).Select(x => x.Member).ToList();
    }
}
