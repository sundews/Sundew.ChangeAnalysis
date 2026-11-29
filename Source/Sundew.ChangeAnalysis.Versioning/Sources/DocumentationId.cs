// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DocumentationId.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System;
using System.Collections.Generic;
using System.Linq;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A documentation comment id taken apart, so that the declaration it is the id of can be found among the declarations of a source file.
/// A declaration is matched by the name of its type and its own name. Overloads are told apart by their parameters: the number of them, and the names of their types
/// without namespaces and type arguments, which is what both a documentation comment id and the text of a declaration have.
/// The accessors of a property, an indexer or an event are matched with their declaration, and the members of an extension block with the static class that implements them.
/// </summary>
/// <param name="Kind">The kind of the id: <c>T</c>, <c>M</c>, <c>P</c>, <c>F</c> or <c>E</c>.</param>
/// <param name="TypeName">The full name of the type, or of the type that contains the member, with <c>.</c> between nested types.</param>
/// <param name="MemberName">The name of the member without its number of type parameters, or <c>null</c> for a type.</param>
/// <param name="ParameterTypes">The names of the types of the parameters, or <c>null</c> when the member has none, as a property.</param>
/// <param name="Arity">The number of type parameters of a method.</param>
/// <param name="ReturnType">The name of the type that a conversion operator converts to, or <c>null</c>.</param>
internal sealed record DocumentationId(char Kind, string TypeName, string? MemberName, IReadOnlyList<string>? ParameterTypes, int Arity, string? ReturnType)
{
    /// <summary>
    /// The score of a declaration whose parameters are the same.
    /// </summary>
    public const int SameParameters = 0;

    /// <summary>
    /// The score of a declaration whose parameters are the same when the nullability of their types is left out.
    /// </summary>
    public const int SameParametersButNullability = 1;

    /// <summary>
    /// The score of a declaration with as many parameters, of other types.
    /// </summary>
    public const int SameNumberOfParameters = 2;

    /// <summary>
    /// The score of a declaration with another number of parameters.
    /// </summary>
    public const int OtherParameters = 3;

    private const string ConstructorName = "#ctor";
    private const string StaticConstructorName = "#cctor";
    private const string FinalizerName = "Finalize";
    private const string ImplicitConversionName = "op_Implicit";
    private const string ExplicitConversionName = "op_Explicit";
    private const string CheckedExplicitConversionName = "op_CheckedExplicit";
    private const string OperatorPrefix = "op_";
    private const string CheckedPrefix = "op_Checked";
    private const string ExtensionSegment = "+extension";
    private const string IndexerName = "Item";
    private const string TupleName = "ValueTuple";
    private const string NullableName = "Nullable";
    private const char Separator = '|';
    private const char TypeParameterMark = '`';
    private const char NullableMark = '?';

    private static readonly string[] ParameterModifiers = ["ref ", "out ", "in ", "params ", "this ", "scoped ", "readonly "];
    private static readonly string[] TypeDeclaredMethods = ["Invoke", "BeginInvoke", "EndInvoke", ConstructorName, "Deconstruct", "Equals", "GetHashCode", "ToString", "PrintMembers", "<Clone>$", "op_Equality", "op_Inequality"];
    private static readonly string[] GetterPrefixes = ["get_"];
    private static readonly string[] SetterPrefixes = ["set_"];
    private static readonly string[] EventAccessorPrefixes = ["add_", "remove_"];

    private static readonly Dictionary<string, string> OperatorTokens = new(StringComparer.Ordinal)
    {
        ["op_Addition"] = "+",
        ["op_Subtraction"] = "-",
        ["op_Multiply"] = "*",
        ["op_Division"] = "/",
        ["op_Modulus"] = "%",
        ["op_BitwiseAnd"] = "&",
        ["op_BitwiseOr"] = "|",
        ["op_ExclusiveOr"] = "^",
        ["op_LeftShift"] = "<<",
        ["op_RightShift"] = ">>",
        ["op_UnsignedRightShift"] = ">>>",
        ["op_Equality"] = "==",
        ["op_Inequality"] = "!=",
        ["op_LessThan"] = "<",
        ["op_GreaterThan"] = ">",
        ["op_LessThanOrEqual"] = "<=",
        ["op_GreaterThanOrEqual"] = ">=",
        ["op_UnaryNegation"] = "-",
        ["op_UnaryPlus"] = "+",
        ["op_LogicalNot"] = "!",
        ["op_OnesComplement"] = "~",
        ["op_Increment"] = "++",
        ["op_Decrement"] = "--",
        ["op_True"] = "true",
        ["op_False"] = "false",
        ["op_AdditionAssignment"] = "+=",
        ["op_SubtractionAssignment"] = "-=",
        ["op_MultiplicationAssignment"] = "*=",
        ["op_DivisionAssignment"] = "/=",
        ["op_ModulusAssignment"] = "%=",
        ["op_BitwiseAndAssignment"] = "&=",
        ["op_BitwiseOrAssignment"] = "|=",
        ["op_ExclusiveOrAssignment"] = "^=",
        ["op_LeftShiftAssignment"] = "<<=",
        ["op_RightShiftAssignment"] = ">>=",
        ["op_UnsignedRightShiftAssignment"] = ">>>=",
        ["op_IncrementAssignment"] = "++",
        ["op_DecrementAssignment"] = "--",
    };

    private static readonly Dictionary<string, string> TypeKeywords = new(StringComparer.Ordinal)
    {
        ["bool"] = "Boolean",
        ["byte"] = "Byte",
        ["sbyte"] = "SByte",
        ["char"] = "Char",
        ["decimal"] = "Decimal",
        ["double"] = "Double",
        ["float"] = "Single",
        ["int"] = "Int32",
        ["uint"] = "UInt32",
        ["nint"] = "IntPtr",
        ["nuint"] = "UIntPtr",
        ["long"] = "Int64",
        ["ulong"] = "UInt64",
        ["short"] = "Int16",
        ["ushort"] = "UInt16",
        ["object"] = "Object",
        ["dynamic"] = "Object",
        ["string"] = "String",
        ["void"] = "Void",
    };

    /// <summary>
    /// Gets a value indicating whether the member of this id is one that the declaration of a type can declare without a declaration of its own:
    /// the methods of a delegate, a primary constructor, and the properties and the members that the compiler writes for a positional record.
    /// </summary>
    public bool CanBeDeclaredByType => this.Kind == 'P'
        || (this.Kind == 'M' && (TypeDeclaredMethods.Contains(this.MemberName, StringComparer.Ordinal) || GetAccessedName(this.MemberName!, GetterPrefixes) != null || GetAccessedName(this.MemberName!, SetterPrefixes) != null));

    /// <summary>
    /// Takes a documentation comment id apart. What <see cref="Finding.SymbolId"/> adds for a parameter or a type parameter is left out, so that the id is that of its member or type.
    /// </summary>
    /// <param name="id">The id, such as <c>M:Shop.Order.Total(System.Int32)</c>.</param>
    /// <param name="documentationId">The id taken apart.</param>
    /// <returns><c>true</c> when the id is that of a type or a member.</returns>
    public static bool TryParse(string id, out DocumentationId documentationId)
    {
        documentationId = null!;
        if (id.Length < 3 || id[1] != ':' || id[0] is not ('T' or 'M' or 'P' or 'F' or 'E'))
        {
            return false;
        }

        var body = id[2..];

        // A parameter is its member followed by its name in square brackets, and a type parameter its type or method followed by its name in angle brackets.
        if (body.EndsWith(']') && body.LastIndexOf('[') is var bracket and > 0 && body[bracket - 1] != '[')
        {
            body = body[..bracket];
        }
        else if (body.EndsWith('>') && body.LastIndexOf('<') is var angle and > 0)
        {
            body = body[..angle];
        }

        // A conversion operator writes the type it converts to after a ~.
        string? returnType = null;
        var tilde = body.LastIndexOf('~');
        if (tilde > 0 && body.LastIndexOf(')') < tilde)
        {
            returnType = GetIdTypeName(body[(tilde + 1)..]);
            body = body[..tilde];
        }

        // A method without parameters has no parentheses in its id, so for a method it means none.
        IReadOnlyList<string>? parameterTypes = id[0] == 'M' ? [] : null;
        var open = body.IndexOf('(', StringComparison.Ordinal);
        if (open >= 0)
        {
            parameterTypes = SplitParameters(body, open, ')').Select(GetIdTypeName).ToList();
            body = body[..open];
        }

        if (id[0] == 'T')
        {
            documentationId = new DocumentationId('T', body, null, null, 0, null);
            return true;
        }

        var dot = body.LastIndexOf('.');
        if (dot <= 0)
        {
            return false;
        }

        var memberName = body[(dot + 1)..];
        var arityIndex = memberName.IndexOf("``", StringComparison.Ordinal);
        var arity = arityIndex >= 0 && int.TryParse(memberName[(arityIndex + 2)..], out var parsedArity) ? parsedArity : 0;
        documentationId = new DocumentationId(id[0], body[..dot], arityIndex >= 0 ? memberName[..arityIndex] : memberName, parameterTypes, arity, returnType);
        return true;
    }

    /// <summary>
    /// Gets the number of parameters and of type parameters of a declaration, from its key.
    /// </summary>
    /// <param name="key">The key of the declaration.</param>
    /// <returns>The numbers.</returns>
    public static (int Parameters, int Arity) GetShape(string key)
    {
        return (GetDeclarationParameterTypes(key).Count, GetDeclarationArity(key));
    }

    /// <summary>
    /// Tells how well the specified declaration matches the id.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>One of the scores, the lower the better, or <c>null</c> when the declaration is not the one of the id.</returns>
    public int? Match(SourceDeclaration declaration)
    {
        if (this.Kind == 'T')
        {
            return declaration.Kind == DeclarationKind.Type && declaration.MetadataName != null && Normalize(declaration.MetadataName) == this.TypeName ? SameParameters : null;
        }

        if (declaration.ContainerMetadataName == null || (IsExplicitImplementation(declaration.Key) && !this.MemberName!.Contains('#', StringComparison.Ordinal)))
        {
            return null;
        }

        // The members of an extension block are implemented by the static class that declares the block, whose methods take the receiver first.
        var container = declaration.ContainerMetadataName;
        var extension = container.LastIndexOf(ExtensionSegment, StringComparison.Ordinal);
        var isExtensionMember = extension > 0 && container.IndexOf('+', extension + 1) < 0;
        if (Normalize(isExtensionMember ? container[..extension] : container) != this.TypeName)
        {
            return null;
        }

        if (this.GetExpectedParameters(declaration) is not { } expectedParameters)
        {
            return null;
        }

        if (expectedParameters.Count == 0 && this.ParameterTypes == null)
        {
            return SameParameters;
        }

        var declarationTypes = GetDeclarationParameterTypes(declaration.Key);
        var score = Compare(expectedParameters, declarationTypes);
        return isExtensionMember && expectedParameters.Count > 0 ? Math.Min(score, Compare(expectedParameters.Skip(1).ToList(), declarationTypes)) : score;
    }

    /// <summary>
    /// Gets a value indicating whether the specified declaration is that of the type that contains the member of this id.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns><c>true</c> when this is the id of a member and the declaration that of its type.</returns>
    public bool IsMemberOf(SourceDeclaration declaration)
    {
        return this.Kind != 'T' && declaration.Kind == DeclarationKind.Type && declaration.MetadataName != null && Normalize(declaration.MetadataName) == this.TypeName;
    }

    private static int Compare(IReadOnlyList<string> idTypes, IReadOnlyList<string> declarationTypes)
    {
        if (idTypes.Count != declarationTypes.Count)
        {
            return OtherParameters;
        }

        // A type parameter has a position in an id and a name in a declaration, so it matches any name. A reference type that can be null has no ? in an id.
        var pairs = idTypes.Zip(declarationTypes).Where(x => !x.First.StartsWith(TypeParameterMark)).ToList();
        if (pairs.All(x => string.Equals(x.First, x.Second, StringComparison.Ordinal)))
        {
            return SameParameters;
        }

        return pairs.All(x => string.Equals(x.First.TrimEnd(NullableMark), x.Second.TrimEnd(NullableMark), StringComparison.Ordinal)) ? SameParametersButNullability : SameNumberOfParameters;
    }

    private static string Normalize(string metadataName)
    {
        return metadataName.Replace('+', '.');
    }

    private static List<string> SplitParameters(string text, int open, char closeCharacter)
    {
        // The parameters are separated by commas outside of the brackets of generic types, arrays and tuples.
        var parameters = new List<string>();
        var depth = 0;
        var start = open + 1;
        for (var index = open + 1; index < text.Length; index++)
        {
            var character = text[index];
            if (character == closeCharacter && depth == 0)
            {
                var last = text[start..index].Trim();
                if (last.Length > 0 || parameters.Count > 0)
                {
                    parameters.Add(last);
                }

                return parameters;
            }

            switch (character)
            {
                case '(' or '{' or '[' or '<':
                    depth++;
                    break;
                case ')' or '}' or ']' or '>':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parameters.Add(text[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }

        return parameters;
    }

    private static string GetIdTypeName(string type)
    {
        // An id writes a type with its namespace, its type arguments in braces, @ for a reference and * for a pointer, and a nullable value type as System.Nullable{T}.
        var name = type.TrimEnd('@', '*');
        var arraySuffix = GetArraySuffix(ref name);
        var braces = name.IndexOf('{', StringComparison.Ordinal);
        if (braces >= 0)
        {
            var simpleName = GetSimpleName(name[..braces]);
            if (simpleName == NullableName && name.EndsWith('}'))
            {
                return GetIdTypeName(name[(braces + 1)..^1]) + NullableMark + arraySuffix;
            }

            name = name[..braces];
        }

        return GetSimpleName(name) + arraySuffix;
    }

    private static string GetDeclarationTypeName(string parameter)
    {
        // A declaration writes a type as its text: maybe a keyword, maybe with its namespace, with its type arguments in angle brackets and ? when it can be null.
        var name = parameter;
        foreach (var modifier in ParameterModifiers)
        {
            while (name.StartsWith(modifier, StringComparison.Ordinal))
            {
                name = name[modifier.Length..];
            }
        }

        // A default value is no part of the type.
        if (TopLevelIndexOf(name, '=') is var equals and >= 0)
        {
            name = name[..equals].TrimEnd();
        }

        name = name.TrimEnd('*');
        string baseName;
        string suffix;
        if (name.StartsWith('('))
        {
            var close = FindClose(name, 0);
            baseName = TupleName;
            suffix = close < 0 ? string.Empty : name[(close + 1)..];
        }
        else
        {
            var angle = name.IndexOf('<', StringComparison.Ordinal);
            var close = angle < 0 ? -1 : FindClose(name, angle);
            var end = angle < 0 ? name.IndexOfAny(['?', '[']) : angle;
            baseName = end < 0 ? name : name[..end];
            suffix = close >= 0 ? name[(close + 1)..] : end < 0 ? string.Empty : name[end..];
            baseName = baseName.Replace("global::", string.Empty, StringComparison.Ordinal);
            baseName = TypeKeywords.TryGetValue(baseName, out var keywordName) ? keywordName : GetSimpleName(baseName);
            if (baseName == NullableName && angle >= 0 && close > angle)
            {
                return GetDeclarationTypeName(name[(angle + 1)..close]).TrimEnd(NullableMark) + NullableMark + string.Concat(suffix.Where(x => x is '[' or ']' or '?'));
            }
        }

        // A ? before the brackets of an array is the nullability of its elements, and the brackets say that it is an array.
        var arrayStart = suffix.IndexOf('[', StringComparison.Ordinal);
        var elementNullability = arrayStart < 0 ? suffix : suffix[..arrayStart];
        var arraySuffix = arrayStart < 0 ? string.Empty : string.Concat(suffix[arrayStart..].Where(x => x is '[' or ']'));
        return baseName + (elementNullability.Contains(NullableMark) ? NullableMark.ToString() : string.Empty) + arraySuffix;
    }

    private static int FindClose(string text, int open)
    {
        var depth = 0;
        for (var index = open; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '<' or '[':
                    depth++;
                    break;
                case ')' or '>' or ']':
                    depth--;
                    if (depth == 0)
                    {
                        return index;
                    }

                    break;
            }
        }

        return -1;
    }

    private static int TopLevelIndexOf(string text, char character)
    {
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '<' or '[':
                    depth++;
                    break;
                case ')' or '>' or ']':
                    depth--;
                    break;
                default:
                    if (text[index] == character && depth == 0)
                    {
                        return index;
                    }

                    break;
            }
        }

        return -1;
    }

    private static string GetArraySuffix(ref string name)
    {
        var bracket = name.IndexOf('[', StringComparison.Ordinal);
        if (bracket < 0)
        {
            return string.Empty;
        }

        var suffix = string.Concat(name[bracket..].Where(x => x is '[' or ']'));
        name = name[..bracket];
        return suffix;
    }

    private static string GetSimpleName(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name : name[(dot + 1)..];
    }

    private static string GetSegment(string key)
    {
        return key[(key.LastIndexOf(Separator) + 1)..];
    }

    private static bool IsExplicitImplementation(string key)
    {
        // The name in the last part of the key of an explicit implementation starts with its interface, such as M:IEnumerable.GetEnumerator() or I:IList.[int].
        var segment = GetSegment(key);
        if (segment.Length < 2 || segment[1] != ':' || segment[0] is 'O' or 'C' or 'D' or 'T' or 'N')
        {
            return false;
        }

        var end = segment.IndexOfAny(['(', '[']);
        var name = end < 0 ? segment[2..] : segment[2..end];
        return name.Contains('.', StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> GetDeclarationParameterTypes(string key)
    {
        // The last part of the key is that of the declaration itself, such as M:Total(int,string), with the types of its parameters in parentheses, or in brackets for an indexer.
        var segment = GetSegment(key);
        if (segment.StartsWith("I:", StringComparison.Ordinal) && segment.IndexOf('[', StringComparison.Ordinal) is var bracket and >= 0)
        {
            return SplitParameters(segment, bracket, ']').Select(GetDeclarationTypeName).ToList();
        }

        var open = segment.IndexOf('(', StringComparison.Ordinal);
        return open < 0 ? [] : SplitParameters(segment, open, ')').Select(GetDeclarationTypeName).ToList();
    }

    private static int GetDeclarationArity(string key)
    {
        // A generic method has the number of its type parameters after its name: M:Get`1(int).
        var segment = GetSegment(key);
        var end = segment.IndexOf('(', StringComparison.Ordinal);
        var name = end < 0 ? segment : segment[..end];
        var mark = name.LastIndexOf(TypeParameterMark);
        return mark >= 0 && int.TryParse(name[(mark + 1)..], out var arity) ? arity : 0;
    }

    private static string? GetAccessedName(string name, string[] prefixes)
    {
        var prefix = prefixes.FirstOrDefault(x => name.StartsWith(x, StringComparison.Ordinal));
        return prefix == null ? null : name[prefix.Length..];
    }

    private static bool IsOperator(string name, string declarationName)
    {
        if (name is ImplicitConversionName or ExplicitConversionName or CheckedExplicitConversionName)
        {
            var keyword = name switch
            {
                ImplicitConversionName => "implicit ",
                ExplicitConversionName => "explicit ",
                _ => "explicitchecked ",
            };
            return declarationName.StartsWith(keyword, StringComparison.Ordinal);
        }

        // A checked operator is named op_Checked followed by the name of the operator, and it is declared with checked before its token.
        var isChecked = name.StartsWith(CheckedPrefix, StringComparison.Ordinal);
        var uncheckedName = isChecked ? OperatorPrefix + name[CheckedPrefix.Length..] : name;
        return OperatorTokens.TryGetValue(uncheckedName, out var token) && declarationName == (isChecked ? "checked" : string.Empty) + token;
    }

    private IReadOnlyList<string>? GetExpectedParameters(SourceDeclaration declaration)
    {
        // The parameters that the declaration is to have, when it is the one of the id, or null when it cannot be.
        var name = this.MemberName!;
        var parameters = this.ParameterTypes ?? [];
        switch (this.Kind, declaration.Kind)
        {
            case ('M', DeclarationKind.Method):
                return declaration.Name == name && GetDeclarationArity(declaration.Key) == this.Arity ? parameters : null;
            case ('M', DeclarationKind.Constructor):
                return (name == ConstructorName && declaration.Name == ".ctor") || (name == StaticConstructorName && declaration.Name == ".cctor") || (name == FinalizerName && declaration.Name == FinalizerName) ? parameters : null;
            case ('M', DeclarationKind.Operator):
                if (!IsOperator(name, declaration.Name))
                {
                    return null;
                }

                // Conversions to different types have the same parameters, and the type they convert to tells them apart.
                var space = declaration.Name.IndexOf(' ', StringComparison.Ordinal);
                return this.ReturnType != null && space > 0 && GetDeclarationTypeName(declaration.Name[(space + 1)..]).TrimEnd(NullableMark) != this.ReturnType.TrimEnd(NullableMark) ? null : parameters;
            case ('M', DeclarationKind.Property):
                // A getter has the parameters of its property, which has none, and a setter its value as well.
                return GetAccessedName(name, GetterPrefixes) == declaration.Name ? parameters : GetAccessedName(name, SetterPrefixes) == declaration.Name && parameters.Count > 0 ? parameters.Take(parameters.Count - 1).ToList() : null;
            case ('M', DeclarationKind.Indexer):
                return GetAccessedName(name, GetterPrefixes) == IndexerName ? parameters : GetAccessedName(name, SetterPrefixes) == IndexerName && parameters.Count > 0 ? parameters.Take(parameters.Count - 1).ToList() : null;
            case ('M', DeclarationKind.Event):
                return GetAccessedName(name, EventAccessorPrefixes) == declaration.Name ? [] : null;
            case ('P', DeclarationKind.Indexer):
                return parameters.Count > 0 ? parameters : null;
            case ('P', DeclarationKind.Property):
                return parameters.Count == 0 && declaration.Name == name ? parameters : null;
            case ('F', DeclarationKind.Field or DeclarationKind.EnumMember):
            case ('E', DeclarationKind.Event):
                return declaration.Name == name ? parameters : null;
            default:
                return null;
        }
    }
}
