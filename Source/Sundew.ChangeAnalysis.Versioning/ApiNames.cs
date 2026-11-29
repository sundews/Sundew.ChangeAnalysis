// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiNames.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Globalization;
using Microsoft.CodeAnalysis;

/// <summary>
/// Names symbols for people and for files: how a symbol is written in a message, and the id that identifies it in a result.
/// </summary>
internal static class ApiNames
{
    private const string AssemblyIdPrefix = "A:";

    /// <summary>
    /// Gets the id of a symbol: its documentation comment id, and for the symbols that have none an id that is built from the one of the symbol that contains it.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The id.</returns>
    public static string GetId(ISymbol symbol)
    {
        return symbol switch
        {
            IAssemblySymbol assembly => AssemblyIdPrefix + assembly.Name,
            IParameterSymbol parameter => $"{GetId(parameter.ContainingSymbol)}[{parameter.Name}]",
            ITypeParameterSymbol typeParameter => $"{GetId(typeParameter.ContainingSymbol)}<{typeParameter.Name}>",
            _ => symbol.GetDocumentationCommentId() ?? Display(symbol),
        };
    }

    /// <summary>
    /// Gets a symbol the way it is written in C#, with the namespace and the types that contain it.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The text.</returns>
    public static string Display(ISymbol symbol)
    {
        return symbol switch
        {
            IAssemblySymbol assembly => assembly.Name,
            IParameterSymbol parameter => parameter.Name,
            ITypeParameterSymbol typeParameter => typeParameter.Name,
            _ => symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
        };
    }

    /// <summary>
    /// Gets what a symbol is and its name, such as: method 'Shop.Order.Total(int)'.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The text.</returns>
    public static string Describe(ISymbol symbol)
    {
        return symbol switch
        {
            IParameterSymbol parameter => $"parameter '{parameter.Name}' of the {Describe(parameter.ContainingSymbol)}",
            ITypeParameterSymbol typeParameter => $"type parameter '{typeParameter.Name}' of the {Describe(typeParameter.ContainingSymbol)}",
            _ => $"{GetKind(symbol)} '{Display(symbol)}'",
        };
    }

    /// <summary>
    /// Gets what an attribute is on: a symbol, or the value that a method returns.
    /// </summary>
    /// <param name="target">The symbol.</param>
    /// <param name="isOnReturnValue">Whether the attribute is on the value that the symbol returns.</param>
    /// <returns>The text.</returns>
    public static string DescribeTarget(ISymbol target, bool isOnReturnValue)
    {
        return isOnReturnValue ? $"return value of the {Describe(target)}" : Describe(target);
    }

    public static string GetKind(ISymbol symbol)
    {
        return symbol switch
        {
            IAssemblySymbol => "assembly",
            INamedTypeSymbol type => GetKind(ApiSymbols.GetTypeKind(type)),
            IMethodSymbol { MethodKind: MethodKind.Constructor } => "constructor",
            IMethodSymbol { MethodKind: MethodKind.Conversion } => "conversion",
            IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } => "operator",
            IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } => "accessor",
            IMethodSymbol => "method",
            IPropertySymbol { IsIndexer: true } => "indexer",
            IPropertySymbol => "property",
            IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => "enum member",
            IFieldSymbol { IsConst: true } => "constant",
            IFieldSymbol => "field",
            IEventSymbol => "event",
            IParameterSymbol => "parameter",
            ITypeParameterSymbol => "type parameter",
            _ => "symbol",
        };
    }

    public static string GetKind(ApiTypeKind typeKind)
    {
        return typeKind switch
        {
            ApiTypeKind.Class => "class",
            ApiTypeKind.Record => "record",
            ApiTypeKind.Struct => "struct",
            ApiTypeKind.RefStruct => "ref struct",
            ApiTypeKind.Interface => "interface",
            ApiTypeKind.Enum => "enum",
            ApiTypeKind.Delegate => "delegate",
            _ => "union",
        };
    }

    public static string GetAccessibility(ISymbol symbol)
    {
        return symbol.DeclaredAccessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.Protected => "protected",
            Accessibility.Internal => "internal",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.ProtectedAndInternal => "private protected",
            Accessibility.Private => "private",
            _ => "not accessible",
        };
    }

    public static string GetModifier(ApiModifier modifier)
    {
        return modifier switch
        {
            ApiModifier.Static => "static",
            ApiModifier.Sealed => "sealed",
            ApiModifier.Abstract => "abstract",
            ApiModifier.ReadOnly => "readonly",
            ApiModifier.Required => "required",
            _ => "closed",
        };
    }

    public static string GetVirtuality(ApiVirtuality virtuality)
    {
        return virtuality switch
        {
            ApiVirtuality.None => "not virtual",
            ApiVirtuality.Virtual => "virtual",
            ApiVirtuality.Abstract => "abstract",
            ApiVirtuality.Override => "an override",
            _ => "a sealed override",
        };
    }

    public static string GetRefKind(RefKind refKind)
    {
        return refKind switch
        {
            RefKind.Ref => "by ref",
            RefKind.Out => "as out",
            RefKind.In => "as in",
            RefKind.RefReadOnlyParameter => "by ref readonly",
            _ => "by value",
        };
    }

    public static string GetReturnRefKind(RefKind refKind)
    {
        return refKind switch
        {
            RefKind.Ref => "by ref",
            RefKind.RefReadOnly => "by ref readonly",
            _ => "by value",
        };
    }

    public static string GetScope(ScopedKind scopedKind)
    {
        return scopedKind switch
        {
            ScopedKind.ScopedRef => "scoped ref",
            ScopedKind.ScopedValue => "scoped",
            _ => "not scoped",
        };
    }

    public static string GetVariance(VarianceKind variance)
    {
        return variance switch
        {
            VarianceKind.In => "in",
            VarianceKind.Out => "out",
            _ => "none",
        };
    }

    /// <summary>
    /// Gets the type of a member the way it is written in C#: the type of a field, property or event, and the type that a method returns.
    /// </summary>
    /// <param name="member">The member.</param>
    /// <returns>The text.</returns>
    public static string DisplayType(ISymbol member)
    {
        var (type, refKind) = member switch
        {
            IMethodSymbol method => (method.ReturnType, method.RefKind),
            IPropertySymbol property => (property.Type, property.RefKind),
            IFieldSymbol field => (field.Type, field.RefKind),
            IEventSymbol @event => (@event.Type, RefKind.None),
            IParameterSymbol parameter => (parameter.Type, RefKind.None),
            _ => ((ITypeSymbol?)null, RefKind.None),
        };
        var prefix = refKind switch
        {
            RefKind.Ref => "ref ",
            RefKind.RefReadOnly => "ref readonly ",
            _ => string.Empty,
        };
        return prefix + (type == null ? string.Empty : type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat));
    }

    public static string DisplayAttribute(AttributeData attribute)
    {
        return attribute.AttributeClass == null ? "?" : attribute.AttributeClass.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
    }

    /// <summary>
    /// Gets the value of a constant or of a default value as text that is the same whatever the culture.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The text.</returns>
    public static string FormatConstant(object? value)
    {
        return value switch
        {
            null => "null",
            string text => $"\"{text}\"",
            char character => $"'{character}'",
            bool boolean => boolean ? "true" : "false",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }
}
