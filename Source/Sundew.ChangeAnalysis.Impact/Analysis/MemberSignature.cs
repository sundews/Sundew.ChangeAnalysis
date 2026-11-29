// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MemberSignature.cs" company="Sundews">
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
/// Compares what a declaration says about its parameters with what the id of a symbol says about them.
/// A declaration names the types as they are written and a symbol by their full names, so the two are compared by the name of the type alone:
/// that tells the overloads of a member apart without knowing what the names of a file stand for.
/// </summary>
internal static class MemberSignature
{
    private const char KeySeparator = '|';
    private const char NameSeparator = '.';
    private const char ParameterSeparator = ',';
    private const char ReturnTypeSeparator = '~';
    private const char ByReference = '@';
    private const char Pointer = '*';
    private const char Nullable = '?';
    private const char TypeParameter = '`';
    private const char TypeArguments = '<';
    private const char SymbolTypeArguments = '{';
    private const char Tuple = '(';
    private const char ConstraintNameSeparator = ':';
    private const string MethodTypeParameter = "``";
    private const string ConstraintsPrefix = " where ";
    private const string ConstraintsSeparator = ") where ";
    private const string ValueTypeConstraint = "struct";
    private const string UnmanagedConstraint = "unmanaged";
    private const string AliasSeparator = "::";
    private const string TupleName = "ValueTuple";
    private const string NullableName = "Nullable";
    private const int KindPrefixLength = 2;
    private static readonly string[] ReferenceKinds = ["ref ", "out ", "in "];

    // The names of the types that the keywords stand for.
    private static readonly Dictionary<string, string> KeywordTypes = new(StringComparer.Ordinal)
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
    };

    /// <summary>
    /// Gets a value indicating whether the specified declaration implements an interface member explicitly.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns><c>true</c>, if the declaration names the interface it implements, otherwise <c>false</c>.</returns>
    public static bool IsExplicitImplementation(SourceDeclaration declaration)
    {
        // The interface is written in front of the name of the member, and nothing else of a name has a separator.
        var segment = GetSegment(declaration.Key);
        var parametersStart = FindParametersStart(segment);
        return segment.AsSpan(0, parametersStart < 0 ? segment.Length : parametersStart).Contains(NameSeparator);
    }

    /// <summary>
    /// Gets the types of the parameters of the specified declaration as they are written.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>The types, or <c>null</c> when the declaration is not one that has parameters.</returns>
    public static string[]? GetParameters(SourceDeclaration declaration)
    {
        var segment = GetSegment(declaration.Key);
        var parametersStart = FindParametersStart(segment);
        return parametersStart < 0 ? null : Split(segment.Substring(parametersStart + 1, segment.Length - parametersStart - 2));
    }

    /// <summary>
    /// Gets the types of the parameters that the specified symbol id has.
    /// </summary>
    /// <param name="symbolId">The id of a symbol, such as <c>M:Shop.Calculator.Add(System.Int32,System.Int32)</c>.</param>
    /// <returns>The types, which are none for a symbol without parameters.</returns>
    public static string[] GetParameters(string symbolId)
    {
        // A conversion has the type it converts to after its parameters.
        var returnTypeIndex = symbolId.LastIndexOf(")" + ReturnTypeSeparator, StringComparison.Ordinal);
        var id = returnTypeIndex < 0 ? symbolId : symbolId.Substring(0, returnTypeIndex + 1);
        var parametersStart = FindParametersStart(id);
        return parametersStart < 0 ? [] : Split(id.Substring(parametersStart + 1, id.Length - parametersStart - 2));
    }

    /// <summary>
    /// Gets the type that the conversion with the specified symbol id converts to.
    /// </summary>
    /// <param name="symbolId">The id of a symbol, such as <c>M:Shop.Money.op_Implicit(Shop.Money)~System.Decimal</c>.</param>
    /// <returns>The type, or <c>null</c> when the symbol is not a conversion.</returns>
    public static string? GetReturnType(string symbolId)
    {
        var returnTypeIndex = symbolId.LastIndexOf(")" + ReturnTypeSeparator, StringComparison.Ordinal);
        return returnTypeIndex < 0 ? null : symbolId.Substring(returnTypeIndex + 2);
    }

    /// <summary>
    /// Gets a value indicating whether a parameter type of a declaration and one of a symbol id can be the same type.
    /// </summary>
    /// <param name="declaredType">The type as it is written in a declaration, such as <c>ref IList&lt;int&gt;</c>.</param>
    /// <param name="symbolType">The type as a symbol id has it, such as <c>System.Collections.Generic.IList{System.Int32}@</c>.</param>
    /// <param name="valueTypeParameters">The type parameters of the declaration that are constrained to value types, see <see cref="GetValueTypeParameters"/>.</param>
    /// <returns><c>true</c>, if the types have the same name and both or none of them are arrays, otherwise <c>false</c>.</returns>
    public static bool IsSameType(string declaredType, string symbolType, ISet<string> valueTypeParameters)
    {
        var declared = declaredType.AsSpan();
        foreach (var referenceKind in ReferenceKinds)
        {
            if (declared.StartsWith(referenceKind, StringComparison.Ordinal))
            {
                declared = declared.Slice(referenceKind.Length);
                break;
            }
        }

        declared = RemoveSuffixes(declared, out var declaredIsArray, out var isNullable);
        var symbol = RemoveSuffixes(symbolType.AsSpan().TrimEnd(ByReference), out var symbolIsArray, out _);
        if (declaredIsArray != symbolIsArray)
        {
            return false;
        }

        // A type parameter has a position in a symbol id and not the name it is declared with, so any name that can be one is taken for it.
        // One that is constrained to value types and can be null is not the type parameter itself.
        if (symbol.Length > 0 && symbol[0] == TypeParameter)
        {
            return IsTypeParameterName(declared) && !(isNullable && valueTypeParameters.Contains(declared.ToString()));
        }

        var symbolName = GetName(symbol, SymbolTypeArguments, out var symbolArguments);
        if (isNullable && symbolArguments.Length == 1 && symbolName.Equals(NullableName, StringComparison.Ordinal))
        {
            // A value type that can be null is a type of its own, which is constructed from the value type.
            // For a type parameter of the member that is only so when the member constrains it to value types: otherwise it is the type parameter itself.
            return symbolArguments[0].StartsWith(MethodTypeParameter, StringComparison.Ordinal)
                ? valueTypeParameters.Contains(declared.ToString())
                : IsSameType(declared.ToString(), symbolArguments[0], valueTypeParameters);
        }

        if (declared.Length > 1 && declared[0] == Tuple)
        {
            // The elements of a tuple are written with their names, so they are counted and not compared.
            return symbolName.Equals(TupleName, StringComparison.Ordinal) && symbolArguments.Length == Split(declared.Slice(1, declared.Length - 2).ToString()).Length;
        }

        var declaredName = GetName(declared, TypeArguments, out var declaredArguments).ToString();
        if (KeywordTypes.TryGetValue(declaredName, out var keywordType))
        {
            declaredName = keywordType;
        }

        if (!symbolName.Equals(declaredName, StringComparison.Ordinal) || declaredArguments.Length != symbolArguments.Length)
        {
            return false;
        }

        for (var index = 0; index < declaredArguments.Length; index++)
        {
            if (!IsSameType(declaredArguments[index], symbolArguments[index], valueTypeParameters))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Gets the type parameters that the member of the specified declaration constrains to value types.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>The names of the type parameters.</returns>
    public static ISet<string> GetValueTypeParameters(SourceDeclaration declaration)
    {
        var valueTypeParameters = new HashSet<string>(StringComparer.Ordinal);
        var key = declaration.Key;
        var constraintsIndex = key.IndexOf(ConstraintsSeparator, key.LastIndexOf(KeySeparator) + 1, StringComparison.Ordinal);
        if (constraintsIndex < 0)
        {
            return valueTypeParameters;
        }

        foreach (var clause in key.Substring(constraintsIndex + 1).Split([ConstraintsPrefix], StringSplitOptions.RemoveEmptyEntries))
        {
            var nameEnd = clause.IndexOf(ConstraintNameSeparator);
            if (nameEnd > 0 && Split(clause.Substring(nameEnd + 1)).Any(x => x is ValueTypeConstraint or UnmanagedConstraint))
            {
                valueTypeParameters.Add(clause.Substring(0, nameEnd));
            }
        }

        return valueTypeParameters;
    }

    /// <summary>
    /// Gets the number of type parameters that the member of the specified declaration declares.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <returns>The number of type parameters.</returns>
    public static int GetArity(SourceDeclaration declaration)
    {
        var segment = GetSegment(declaration.Key);
        var parametersStart = FindParametersStart(segment);
        return GetArity(segment.AsSpan(0, parametersStart < 0 ? segment.Length : parametersStart));
    }

    /// <summary>
    /// Gets the number of type parameters that the member with the specified symbol id declares.
    /// </summary>
    /// <param name="symbolId">The id of a symbol, such as <c>M:Shop.Catalog.Find``1(System.String)</c>.</param>
    /// <returns>The number of type parameters.</returns>
    public static int GetArity(string symbolId)
    {
        var returnTypeIndex = symbolId.LastIndexOf(")" + ReturnTypeSeparator, StringComparison.Ordinal);
        var id = returnTypeIndex < 0 ? symbolId : symbolId.Substring(0, returnTypeIndex + 1);
        var parametersStart = FindParametersStart(id);
        return GetArity(id.AsSpan(0, parametersStart < 0 ? id.Length : parametersStart));
    }

    private static int GetArity(ReadOnlySpan<char> name)
    {
        // The number of type parameters is written after the name, behind the mark of a type parameter.
        var digitsStart = name.Length;
        while (digitsStart > 0 && char.IsDigit(name[digitsStart - 1]))
        {
            digitsStart--;
        }

        return digitsStart > 0 && digitsStart < name.Length && name[digitsStart - 1] == TypeParameter && int.TryParse(name.Slice(digitsStart).ToString(), out var arity) ? arity : 0;
    }

    private static bool IsTypeParameterName(ReadOnlySpan<char> declaredType)
    {
        if (declaredType.Length == 0 || KeywordTypes.ContainsKey(declaredType.ToString()))
        {
            return false;
        }

        foreach (var character in declaredType)
        {
            if (!char.IsLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static string GetSegment(string key)
    {
        // What the type parameters of a member are constrained to follows its parameters.
        var segment = key.Substring(key.LastIndexOf(KeySeparator) + 1);
        var constraintsIndex = segment.IndexOf(ConstraintsSeparator, StringComparison.Ordinal);
        segment = constraintsIndex < 0 ? segment : segment.Substring(0, constraintsIndex + 1);
        return segment.Length > KindPrefixLength ? segment.Substring(KindPrefixLength) : string.Empty;
    }

    private static int FindParametersStart(string text)
    {
        if (text.Length == 0 || text[text.Length - 1] is not (')' or ']'))
        {
            return -1;
        }

        return FindOpening(text.AsSpan());
    }

    private static int FindOpening(ReadOnlySpan<char> text)
    {
        // The text ends with what closes the list, so what opens it is where the nesting is back at none.
        var depth = 0;
        for (var index = text.Length - 1; index >= 0; index--)
        {
            switch (text[index])
            {
                case ')' or ']' or '>' or '}':
                    depth++;
                    break;
                case '(' or '[' or '<' or '{':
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

    private static int FindClosing(ReadOnlySpan<char> text, int openingIndex)
    {
        var depth = 0;
        for (var index = openingIndex; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(' or '[' or '<' or '{':
                    depth++;
                    break;
                case ')' or ']' or '>' or '}':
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

    private static string[] Split(string parameters)
    {
        if (parameters.Length == 0)
        {
            return [];
        }

        var types = new List<string>();
        var depth = 0;
        var start = 0;
        for (var index = 0; index < parameters.Length; index++)
        {
            switch (parameters[index])
            {
                case '(' or '[' or '<' or '{':
                    depth++;
                    break;
                case ')' or ']' or '>' or '}':
                    depth--;
                    break;
                case ParameterSeparator when depth == 0:
                    types.Add(parameters.Substring(start, index - start));
                    start = index + 1;
                    break;
            }
        }

        types.Add(parameters.Substring(start));
        return types.ToArray();
    }

    private static ReadOnlySpan<char> RemoveSuffixes(ReadOnlySpan<char> type, out bool isArray, out bool isNullable)
    {
        isArray = false;
        isNullable = false;
        while (type.Length > 0)
        {
            switch (type[type.Length - 1])
            {
                case Nullable:
                    type = type.Slice(0, type.Length - 1);
                    isNullable = true;
                    continue;
                case Pointer:
                    type = type.Slice(0, type.Length - 1);
                    isNullable = false;
                    continue;
                case ']' when FindOpening(type) is var opening and > 0:
                    type = type.Slice(0, opening);
                    isArray = true;
                    isNullable = false;
                    continue;
            }

            break;
        }

        return type;
    }

    private static ReadOnlySpan<char> GetName(ReadOnlySpan<char> type, char typeArguments, out string[] arguments)
    {
        arguments = [];
        var name = type;
        var typeArgumentsIndex = type.IndexOf(typeArguments);
        if (typeArgumentsIndex >= 0)
        {
            name = type.Slice(0, typeArgumentsIndex);
            var closingIndex = FindClosing(type, typeArgumentsIndex);
            if (closingIndex > typeArgumentsIndex)
            {
                arguments = Split(type.Slice(typeArgumentsIndex + 1, closingIndex - typeArgumentsIndex - 1).ToString());
            }
        }

        var aliasIndex = name.LastIndexOf(AliasSeparator.AsSpan());
        name = aliasIndex < 0 ? name : name.Slice(aliasIndex + AliasSeparator.Length);
        return name.Slice(name.LastIndexOf(NameSeparator) + 1);
    }
}
