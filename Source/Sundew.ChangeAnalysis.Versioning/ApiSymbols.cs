// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiSymbols.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;

/// <summary>
/// Tells what of an assembly is its public API: the types and members that code outside of the assembly can use, and how far each of them is visible.
/// </summary>
internal static class ApiSymbols
{
    private const string TypeIdPrefix = "T:";
    private const char CompilerGeneratedNameStart = '<';

    private static readonly ConditionalWeakTable<INamedTypeSymbol, StrongBox<bool>> CanBeDerivedFromOutsideCache = new();

    /// <summary>
    /// Gets how far a type or member is visible outside of its assembly.
    /// </summary>
    /// <param name="symbol">The type or member.</param>
    /// <param name="counterpartContainingType">The type that contains the same symbol in the other version of the assembly, when there is one.
    /// A protected symbol counts as visible when either of the two types can be derived from outside of the assembly:
    /// that a class can no longer be derived from is a difference of the class, and is not repeated for each of its protected members.</param>
    /// <returns>The visibility.</returns>
    public static ApiVisibility GetVisibility(ISymbol symbol, INamedTypeSymbol? counterpartContainingType = null)
    {
        var containingType = symbol.ContainingType;
        if (containingType == null)
        {
            return symbol.DeclaredAccessibility == Accessibility.Public ? ApiVisibility.Public : ApiVisibility.NotVisible;
        }

        var visibility = GetMemberVisibility(symbol, CanBeDerivedFromOutside(containingType) || (counterpartContainingType != null && CanBeDerivedFromOutside(counterpartContainingType)));
        if (visibility == ApiVisibility.NotVisible)
        {
            return visibility;
        }

        // A member is at most as visible as its type.
        var typeVisibility = GetVisibility(containingType);
        return visibility < typeVisibility ? visibility : typeVisibility;
    }

    /// <summary>
    /// Gets how far a member of a type is visible outside of its assembly, for a type that is visible itself.
    /// How far the type is visible plays no part: that it changed is a difference of the type, and is not repeated for each of its members.
    /// </summary>
    /// <param name="member">The member, which can be a nested type or an accessor.</param>
    /// <param name="canBeDerived">Whether types outside of the assembly can derive from the type of the member, so that they can use its protected members.</param>
    /// <returns>The visibility.</returns>
    public static ApiVisibility GetMemberVisibility(ISymbol member, bool canBeDerived)
    {
        return member.DeclaredAccessibility switch
        {
            Accessibility.Public => ApiVisibility.Public,
            Accessibility.Protected or Accessibility.ProtectedOrInternal => canBeDerived ? ApiVisibility.Protected : ApiVisibility.NotVisible,
            _ => ApiVisibility.NotVisible,
        };
    }

    /// <summary>
    /// Gets whether types outside of the assembly can derive from a class or implement an interface.
    /// A class can be derived from when it is not sealed, static or closed, has a constructor that a deriving class can call,
    /// and has no abstract member that a deriving class cannot override because it is internal.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>Whether the type can be derived from.</returns>
    public static bool CanBeDerivedFromOutside(INamedTypeSymbol type)
    {
        return CanBeDerivedFromOutsideCache.GetValue(type, static x => new StrongBox<bool>(ComputeCanBeDerivedFromOutside(x))).Value;
    }

    public static bool HasPublicConstructor(INamedTypeSymbol type)
    {
        return type.InstanceConstructors.Any(x => x.DeclaredAccessibility == Accessibility.Public);
    }

    public static ApiTypeKind GetTypeKind(INamedTypeSymbol type)
    {
        return type.TypeKind switch
        {
            TypeKind.Interface => ApiTypeKind.Interface,
            TypeKind.Enum => ApiTypeKind.Enum,
            TypeKind.Delegate => ApiTypeKind.Delegate,

            // That a struct is a record does not show in an assembly, so it is not told apart here either.
            TypeKind.Struct => type.IsUnion ? ApiTypeKind.Union : type.IsRefLikeType ? ApiTypeKind.RefStruct : ApiTypeKind.Struct,
            _ => type.IsUnion ? ApiTypeKind.Union : type.IsRecord ? ApiTypeKind.Record : ApiTypeKind.Class,
        };
    }

    public static ApiVirtuality GetVirtuality(ISymbol member)
    {
        if (member.IsAbstract)
        {
            return ApiVirtuality.Abstract;
        }

        if (member.IsOverride)
        {
            return member.IsSealed ? ApiVirtuality.SealedOverride : ApiVirtuality.Override;
        }

        return member.IsVirtual ? ApiVirtuality.Virtual : ApiVirtuality.None;
    }

    public static bool CanBeOverridden(ISymbol member)
    {
        return (member.IsVirtual || member.IsAbstract || member.IsOverride) && !member.IsSealed;
    }

    public static ISymbol? GetOverridden(ISymbol member)
    {
        return member switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            _ => null,
        };
    }

    /// <summary>
    /// Gets the types of an assembly that can be part of its public API, whether they are visible or not, by their documentation comment ids.
    /// That includes the types that the assembly forwards to another assembly, because code that uses them finds them through this one.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="unresolvedForwardedTypes">Gets the ids of the forwarded types whose assembly is not among the references, so that nothing is known about them.</param>
    /// <returns>The types.</returns>
    public static Dictionary<string, INamedTypeSymbol> GetTypes(IAssemblySymbol assembly, ISet<string> unresolvedForwardedTypes)
    {
        var types = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        AddTypes(assembly.GlobalNamespace, types);
        foreach (var forwardedType in assembly.GetForwardedTypes())
        {
            if (forwardedType.TypeKind == TypeKind.Error)
            {
                var containingNamespace = forwardedType.ContainingNamespace is { IsGlobalNamespace: false } ? forwardedType.ContainingNamespace.ToDisplayString() + "." : string.Empty;
                unresolvedForwardedTypes.Add(TypeIdPrefix + containingNamespace + forwardedType.MetadataName);
            }
            else
            {
                AddType(forwardedType, types);
            }
        }

        return types;
    }

    /// <summary>
    /// Gets the members of a type that can be part of its public API, whether they are visible or not, by their documentation comment ids.
    /// Nested types are not among them, and neither are accessors: they are looked at together with their property or event.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The members.</returns>
    public static Dictionary<string, ISymbol> GetMembers(INamedTypeSymbol type)
    {
        var members = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
        foreach (var member in type.GetMembers())
        {
            if (!IsApiMember(member, type))
            {
                continue;
            }

            var id = member.GetDocumentationCommentId();
            if (id != null)
            {
                members.TryAdd(id, member);
            }
        }

        return members;
    }

    /// <summary>
    /// Gets the classes that a class derives from, the nearest first, without the ones every type of its kind derives from.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The base types.</returns>
    public static IEnumerable<INamedTypeSymbol> GetBaseTypes(INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum or SpecialType.System_MulticastDelegate or SpecialType.System_Delegate)
            {
                yield break;
            }

            yield return baseType;
        }
    }

    /// <summary>
    /// Gets the interfaces of a type that code outside of the assembly can see, which includes the ones of its base types and of its interfaces.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The interfaces.</returns>
    public static IEnumerable<INamedTypeSymbol> GetInterfaces(INamedTypeSymbol type)
    {
        // An interface that is not found in the references is compared by its name.
        return type.AllInterfaces.Where(x => x.TypeKind == TypeKind.Error || GetVisibility(x.OriginalDefinition) != ApiVisibility.NotVisible);
    }

    /// <summary>
    /// Gets the offset of a field of a type with an explicit layout.
    /// </summary>
    /// <param name="field">The field.</param>
    /// <returns>The offset, or <c>null</c> when the field has none.</returns>
    public static int? GetFieldOffset(IFieldSymbol field)
    {
        // The sources say it with an attribute. An assembly has it in its metadata and gives no attribute for it.
        foreach (var attribute in field.GetAttributes())
        {
            if (ApiAttributes.GetName(attribute) == ApiAttributes.FieldOffsetAttribute && attribute.ConstructorArguments is [{ Value: int sourceOffset }])
            {
                return sourceOffset;
            }
        }

        var modules = field.ContainingAssembly?.GetMetadata()?.GetModules();
        if (modules is not { Length: > 0 } || field.MetadataToken == 0)
        {
            return null;
        }

        var handle = MetadataTokens.EntityHandle(field.MetadataToken);
        if (handle.Kind != HandleKind.FieldDefinition)
        {
            return null;
        }

        var offset = modules.Value[0].GetMetadataReader().GetFieldDefinition((FieldDefinitionHandle)handle).GetOffset();
        return offset < 0 ? null : offset;
    }

    private static bool ComputeCanBeDerivedFromOutside(INamedTypeSymbol type)
    {
        if (type.IsClosed)
        {
            return false;
        }

        if (type.TypeKind == TypeKind.Interface)
        {
            return true;
        }

        if (type.TypeKind != TypeKind.Class || type.IsSealed || type.IsStatic)
        {
            return false;
        }

        if (!type.InstanceConstructors.Any(x => x.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
        {
            return false;
        }

        // Only an abstract class can have abstract members that are left to the classes that derive from it.
        for (var declaringType = type; declaringType is { IsAbstract: true }; declaringType = declaringType.BaseType)
        {
            foreach (var member in declaringType.GetMembers())
            {
                if (member.IsAbstract
                    && member is not IMethodSymbol { AssociatedSymbol: not null }
                    && member.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedAndInternal
                    && !IsOverriddenBelow(type, declaringType, member))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsOverriddenBelow(INamedTypeSymbol type, INamedTypeSymbol declaringType, ISymbol abstractMember)
    {
        for (var current = type; current != null && !SymbolEqualityComparer.Default.Equals(current, declaringType); current = current.BaseType)
        {
            foreach (var member in current.GetMembers(abstractMember.Name))
            {
                if (!member.IsAbstract && SymbolEqualityComparer.Default.Equals(GetOverridden(member)?.OriginalDefinition, abstractMember.OriginalDefinition))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AddTypes(INamespaceSymbol containingNamespace, Dictionary<string, INamedTypeSymbol> types)
    {
        foreach (var member in containingNamespace.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol childNamespace:
                    AddTypes(childNamespace, types);
                    break;
                case INamedTypeSymbol type:
                    AddType(type, types);
                    break;
            }
        }
    }

    private static void AddType(INamedTypeSymbol type, Dictionary<string, INamedTypeSymbol> types)
    {
        // The types that the compiler generates have names that cannot be written, and so do the types that it makes of extension blocks:
        // the members of an extension block are part of the API as the static methods that implement them.
        if (type.Name.Length == 0 || type.Name[0] == CompilerGeneratedNameStart || type.IsImplicitClass || type.IsScriptClass || type.IsFileLocal || type.IsExtension || type.HasUnsupportedMetadata)
        {
            return;
        }

        var id = type.GetDocumentationCommentId();
        if (id == null || !types.TryAdd(id, type))
        {
            return;
        }

        foreach (var nestedType in type.GetTypeMembers())
        {
            AddType(nestedType, types);
        }
    }

    private static bool IsApiMember(ISymbol member, INamedTypeSymbol type)
    {
        if (member.Name.Length == 0 || member.Name[0] == CompilerGeneratedNameStart || member.HasUnsupportedMetadata)
        {
            return false;
        }

        return member switch
        {
            IMethodSymbol method when type.TypeKind == TypeKind.Delegate => method.MethodKind == MethodKind.DelegateInvoke,
            IMethodSymbol method => method.MethodKind is MethodKind.Ordinary or MethodKind.Constructor or MethodKind.UserDefinedOperator or MethodKind.Conversion,
            IPropertySymbol property => !IsExplicitImplementation(property, property.ExplicitInterfaceImplementations.Length),
            IEventSymbol @event => !IsExplicitImplementation(@event, @event.ExplicitInterfaceImplementations.Length),

            // An enum has a field for its value besides the fields that are its members.
            IFieldSymbol field => type.TypeKind != TypeKind.Enum || field.IsConst,
            _ => false,
        };
    }

    private static bool IsExplicitImplementation(ISymbol member, int implementedMemberCount)
    {
        // An assembly records every implementation of a static abstract member of an interface as an override, also one that is public and has the name of the member,
        // which is part of the API. An explicit implementation is private and has the name of its interface before its own.
        return implementedMemberCount > 0 && (member.DeclaredAccessibility == Accessibility.Private || member.Name.Contains('.', StringComparison.Ordinal));
    }
}
