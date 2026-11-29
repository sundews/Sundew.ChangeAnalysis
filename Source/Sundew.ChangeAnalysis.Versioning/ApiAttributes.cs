// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiAttributes.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// Tells which attributes are part of the public API and what kind each of them is.
/// The sources and the assembly that is built from them do not give the same attributes: the compiler adds some to the assembly,
/// and others it stores as flags and not as attributes. Neither are compared as attributes, so that both give the same result.
/// </summary>
internal static class ApiAttributes
{
    public const string FieldOffsetAttribute = "System.Runtime.InteropServices.FieldOffsetAttribute";
    public const string AttributeUsageAttribute = "System.AttributeUsageAttribute";
    public const string SupportedOSPlatformAttribute = "System.Runtime.Versioning.SupportedOSPlatformAttribute";
    public const string UnsupportedOSPlatformAttribute = "System.Runtime.Versioning.UnsupportedOSPlatformAttribute";
    public const string SetsRequiredMembersAttribute = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";

    private const string AttributeType = "System.Attribute";
    private const string ObsoleteAttribute = "System.ObsoleteAttribute";
    private const string ExperimentalAttribute = "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";
    private const string ConditionalAttribute = "System.Diagnostics.ConditionalAttribute";
    private const string AllowMultiple = "AllowMultiple";
    private const string Inherited = "Inherited";
    private const int AllAttributeTargets = (int)AttributeTargets.All;

    // The attributes that the compiler adds to an assembly for what the sources say in another way, such as nullable annotations and tuple element names.
    private static readonly string[] CompilerAttributes =
    [
        "System.Runtime.CompilerServices.NullableAttribute",
        "System.Runtime.CompilerServices.NullableContextAttribute",
        "System.Runtime.CompilerServices.NullablePublicOnlyAttribute",
        "System.Runtime.CompilerServices.CompilerGeneratedAttribute",
        "System.Runtime.CompilerServices.IsReadOnlyAttribute",
        "System.Runtime.CompilerServices.IsByRefLikeAttribute",
        "System.Runtime.CompilerServices.IsUnmanagedAttribute",
        "System.Runtime.CompilerServices.RequiresLocationAttribute",
        "System.Runtime.CompilerServices.ScopedRefAttribute",
        "System.Runtime.CompilerServices.RefSafetyRulesAttribute",
        "System.Runtime.CompilerServices.AsyncStateMachineAttribute",
        "System.Runtime.CompilerServices.IteratorStateMachineAttribute",
        "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute",
        "System.Runtime.CompilerServices.ExtensionAttribute",
        "System.Runtime.CompilerServices.ExtensionMarkerAttribute",
        "System.Runtime.CompilerServices.TupleElementNamesAttribute",
        "System.Runtime.CompilerServices.DynamicAttribute",
        "System.Runtime.CompilerServices.NativeIntegerAttribute",
        "System.Runtime.CompilerServices.RequiredMemberAttribute",
        "System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute",
        "System.Runtime.CompilerServices.ParamCollectionAttribute",
        "System.Runtime.CompilerServices.PreserveBaseOverridesAttribute",
        "System.Runtime.CompilerServices.DecimalConstantAttribute",
        "System.Runtime.CompilerServices.DateTimeConstantAttribute",
        "System.Runtime.CompilerServices.UnionAttribute",
        "System.Runtime.CompilerServices.ClosedAttribute",
        "System.Runtime.CompilerServices.CompilationRelaxationsAttribute",
        "System.Runtime.CompilerServices.RuntimeCompatibilityAttribute",
        "System.ParamArrayAttribute",
        "System.Reflection.DefaultMemberAttribute",
        "System.Diagnostics.DebuggableAttribute",
        "System.Diagnostics.DebuggerStepThroughAttribute",
        "System.Diagnostics.DebuggerHiddenAttribute",
        "Microsoft.CodeAnalysis.EmbeddedAttribute",
    ];

    // The attributes that an assembly stores as flags of its metadata, so that only the sources give them as attributes.
    // What they say is compared where a symbol tells it: whether a type is serializable, its layout and how a method is implemented.
    private static readonly string[] PseudoAttributes =
    [
        "System.SerializableAttribute",
        "System.NonSerializedAttribute",
        "System.Runtime.InteropServices.StructLayoutAttribute",
        FieldOffsetAttribute,
        "System.Runtime.InteropServices.DllImportAttribute",
        "System.Runtime.InteropServices.PreserveSigAttribute",
        "System.Runtime.InteropServices.MarshalAsAttribute",
        "System.Runtime.InteropServices.InAttribute",
        "System.Runtime.InteropServices.OutAttribute",
        "System.Runtime.InteropServices.OptionalAttribute",
        "System.Runtime.InteropServices.ComImportAttribute",
        "System.Runtime.InteropServices.DefaultParameterValueAttribute",
        "System.Runtime.CompilerServices.MethodImplAttribute",
        "System.Runtime.CompilerServices.SpecialNameAttribute",
        "System.Runtime.CompilerServices.TypeForwardedToAttribute",
        "System.Runtime.CompilerServices.IndexerNameAttribute",
    ];

    private static readonly FrozenSet<string> NotCompared = CompilerAttributes.Concat(PseudoAttributes).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, ApiAttributeKind> Kinds = new Dictionary<string, ApiAttributeKind>(StringComparer.Ordinal)
    {
        ["System.FlagsAttribute"] = ApiAttributeKind.Flags,
        [ExperimentalAttribute] = ApiAttributeKind.Experimental,
        ["System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute"] = ApiAttributeKind.RequiresCapability,
        ["System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute"] = ApiAttributeKind.RequiresCapability,
        ["System.Diagnostics.CodeAnalysis.RequiresAssemblyFilesAttribute"] = ApiAttributeKind.RequiresCapability,
        ["System.Runtime.Versioning.RequiresPreviewFeaturesAttribute"] = ApiAttributeKind.RequiresCapability,
        ["System.Runtime.CompilerServices.CollectionBuilderAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.InterpolatedStringHandlerAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.InterpolatedStringHandlerArgumentAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.CallerMemberNameAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.CallerFilePathAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.CallerLineNumberAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.CallerArgumentExpressionAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.EnumeratorCancellationAttribute"] = ApiAttributeKind.CompileTime,
        ["System.Runtime.CompilerServices.AsyncMethodBuilderAttribute"] = ApiAttributeKind.CompileTime,
        [SetsRequiredMembersAttribute] = ApiAttributeKind.CompileTime,
        ["System.ComponentModel.TypeConverterAttribute"] = ApiAttributeKind.Serialization,
        ["System.Runtime.CompilerServices.InlineArrayAttribute"] = ApiAttributeKind.InlineArray,
        ["System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute"] = ApiAttributeKind.OverloadResolutionPriority,
        ["System.Diagnostics.DebuggerDisplayAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.DebuggerBrowsableAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.DebuggerTypeProxyAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.DebuggerNonUserCodeAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.DebuggerVisualizerAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.StackTraceHiddenAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.CodeAnalysis.SuppressMessageAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute"] = ApiAttributeKind.Tooling,
        ["System.Diagnostics.CodeAnalysis.StringSyntaxAttribute"] = ApiAttributeKind.Tooling,
        ["System.ComponentModel.EditorBrowsableAttribute"] = ApiAttributeKind.Tooling,
        ["System.CodeDom.Compiler.GeneratedCodeAttribute"] = ApiAttributeKind.Tooling,
        ["System.Runtime.CompilerServices.SkipLocalsInitAttribute"] = ApiAttributeKind.Tooling,
        ["System.Runtime.TargetedPatchingOptOutAttribute"] = ApiAttributeKind.Tooling,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly string[] SerializationNamespaces = ["System.Runtime.Serialization.", "System.Text.Json.Serialization.", "System.Xml.Serialization.", "Newtonsoft.Json."];

    private static readonly string[] ToolingNamespaces = ["JetBrains.Annotations."];

    /// <summary>
    /// Gets the attributes that say when a value is null, with whether the attribute is a promise to the code that uses the symbol.
    /// Adding a promise can only take nullable warnings away, and adding one of the others can give new ones.
    /// </summary>
    public static FrozenDictionary<string, bool> NullableFlowAttributes { get; } = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["System.Diagnostics.CodeAnalysis.AllowNullAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.DisallowNullAttribute"] = false,
        ["System.Diagnostics.CodeAnalysis.MaybeNullAttribute"] = false,
        ["System.Diagnostics.CodeAnalysis.NotNullAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute"] = false,
        ["System.Diagnostics.CodeAnalysis.NotNullWhenAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.MemberNotNullAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute"] = true,
        ["System.Diagnostics.CodeAnalysis.DoesNotReturnIfAttribute"] = true,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string GetName(AttributeData attribute)
    {
        return attribute.AttributeClass == null ? string.Empty : ApiTypeNames.Get(attribute.AttributeClass);
    }

    /// <summary>
    /// Gets the attributes that are compared: the ones that are part of what an assembly tells its consumers, in the form they are compared in.
    /// </summary>
    /// <param name="attributes">The attributes of a symbol.</param>
    /// <returns>The attributes.</returns>
    public static List<ApiAttribute> GetAttributes(ImmutableArray<AttributeData> attributes)
    {
        var result = new List<ApiAttribute>(attributes.Length);
        foreach (var attribute in attributes)
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass == null)
            {
                continue;
            }

            var name = GetName(attribute);
            if (NotCompared.Contains(name) || IsLeftOutOfAssembly(attribute, attributeClass))
            {
                continue;
            }

            // An attribute of a class that consumers cannot see says nothing to them. One whose class is not found in the references is compared by its name.
            if (attributeClass.TypeKind != TypeKind.Error && ApiSymbols.GetVisibility(attributeClass.OriginalDefinition) == ApiVisibility.NotVisible)
            {
                continue;
            }

            result.Add(new ApiAttribute(name, GetText(name, attribute), attribute));
        }

        return result;
    }

    public static ApiAttributeKind GetKind(ApiAttribute attribute)
    {
        if (attribute.Name == ObsoleteAttribute)
        {
            return attribute.Data.ConstructorArguments is [_, { Value: true }] ? ApiAttributeKind.ObsoleteError : ApiAttributeKind.ObsoleteWarning;
        }

        if (Kinds.TryGetValue(attribute.Name, out var kind))
        {
            return kind;
        }

        if (SerializationNamespaces.Any(x => attribute.Name.StartsWith(x, StringComparison.Ordinal)))
        {
            return ApiAttributeKind.Serialization;
        }

        return ToolingNamespaces.Any(x => attribute.Name.StartsWith(x, StringComparison.Ordinal)) ? ApiAttributeKind.Tooling : ApiAttributeKind.Other;
    }

    /// <summary>
    /// Gets whether an attribute is compared on its own, and not as one of the attributes that were added, removed or changed.
    /// </summary>
    /// <param name="name">The full name of the attribute class.</param>
    /// <returns>Whether the attribute is compared on its own.</returns>
    public static bool IsComparedSeparately(string name)
    {
        return name is AttributeUsageAttribute or SupportedOSPlatformAttribute or UnsupportedOSPlatformAttribute || NullableFlowAttributes.ContainsKey(name);
    }

    /// <summary>
    /// Gets whether a symbol is experimental API: it, a symbol that contains it, its module or its assembly has the Experimental attribute.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>Whether the symbol is experimental.</returns>
    public static bool IsExperimental(ISymbol symbol)
    {
        for (var current = symbol; current != null; current = current.ContainingSymbol)
        {
            if (current is INamespaceSymbol)
            {
                continue;
            }

            if (HasAttribute(current, ExperimentalAttribute) || (current is IMethodSymbol { AssociatedSymbol: { } associatedSymbol } && HasAttribute(associatedSymbol, ExperimentalAttribute)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets whether an attribute marks a type or enum as one whose cases consumers handle exhaustively.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="options">The options, which name the attributes.</param>
    /// <returns>Whether the type is marked.</returns>
    public static bool IsExhaustive(INamedTypeSymbol type, ApiComparisonOptions options)
    {
        return type.GetAttributes().Any(x => options.ExhaustiveAttributes.Contains(GetName(x)));
    }

    /// <summary>
    /// Gets where an attribute class can be used, which it says itself or takes over from the attribute class that it derives from.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The usage, or <c>null</c> when the type is not an attribute class.</returns>
    public static (int ValidOn, bool AllowMultiple, bool Inherited)? GetAttributeUsage(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class || !ApiSymbols.GetBaseTypes(type).Any(x => ApiTypeNames.Get(x) == AttributeType))
        {
            return null;
        }

        for (var current = type; current != null; current = current.BaseType)
        {
            foreach (var attribute in current.GetAttributes())
            {
                if (GetName(attribute) == AttributeUsageAttribute && attribute.ConstructorArguments is [{ Value: int validOn }])
                {
                    return (validOn, GetNamedArgument(attribute, AllowMultiple, false), GetNamedArgument(attribute, Inherited, true));
                }
            }
        }

        return (AllAttributeTargets, false, true);
    }

    public static HashSet<string> GetPlatforms(ImmutableArray<AttributeData> attributes, string attributeName)
    {
        return attributes.Where(x => GetName(x) == attributeName).Select(x => x.ConstructorArguments is [{ Value: string platform }] ? platform : string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool GetNamedArgument(AttributeData attribute, string name, bool defaultValue)
    {
        foreach (var namedArgument in attribute.NamedArguments)
        {
            if (namedArgument.Key == name && namedArgument.Value.Value is bool value)
            {
                return value;
            }
        }

        return defaultValue;
    }

    private static bool HasAttribute(ISymbol symbol, string attributeName)
    {
        return symbol.GetAttributes().Any(x => GetName(x) == attributeName);
    }

    private static bool IsLeftOutOfAssembly(AttributeData attribute, INamedTypeSymbol attributeClass)
    {
        // An attribute of a conditional attribute class is only in the assembly when one of its symbols is defined where the attribute is applied.
        // An attribute of an assembly is there, so only one that is applied in sources can be left out.
        var syntaxTree = attribute.ApplicationSyntaxReference?.SyntaxTree;
        if (syntaxTree == null)
        {
            return false;
        }

        var hasCondition = false;
        for (var current = attributeClass; current != null; current = current.BaseType)
        {
            foreach (var conditionalAttribute in current.GetAttributes())
            {
                if (GetName(conditionalAttribute) != ConditionalAttribute || conditionalAttribute.ConstructorArguments is not [{ Value: string condition }])
                {
                    continue;
                }

                if (syntaxTree.Options.PreprocessorSymbolNames.Contains(condition))
                {
                    return false;
                }

                hasCondition = true;
            }
        }

        return hasCondition;
    }

    private static string GetText(string name, AttributeData attribute)
    {
        var arguments = attribute.ConstructorArguments.Select(GetText)
            .Concat(attribute.NamedArguments.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key} = {GetText(x.Value)}"));
        return $"{name}({string.Join(", ", arguments)})";
    }

    private static string GetText(TypedConstant constant)
    {
        if (constant.IsNull)
        {
            return "null";
        }

        return constant.Kind switch
        {
            TypedConstantKind.Array => $"[{string.Join(", ", constant.Values.Select(GetText))}]",
            TypedConstantKind.Type => constant.Value is ITypeSymbol type ? $"typeof({ApiTypeNames.Get(type)})" : "typeof(?)",
            TypedConstantKind.Error => "?",
            _ => constant.ToCSharpString(),
        };
    }
}
