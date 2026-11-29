// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TypeComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

/// <summary>
/// Compares a type of the public API to the same type of the base: what the type is, what it derives from, and then its members.
/// </summary>
internal static class TypeComparer
{
    public static void Compare(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type, ApiVisibility baseVisibility, ApiVisibility visibility)
    {
        if (visibility < baseVisibility)
        {
            context.Add(ApiDifference._VisibilityReduced(baseType, type, baseVisibility, visibility), baseType);
        }
        else if (visibility > baseVisibility)
        {
            context.Add(ApiDifference._VisibilityExpanded(baseType, type, false), baseType);
        }

        var baseKind = ApiSymbols.GetTypeKind(baseType);
        var kind = ApiSymbols.GetTypeKind(type);
        if (baseKind != kind)
        {
            context.Add(ApiDifference._TypeKindChanged(baseType, type, baseKind, kind), baseType);
        }

        var areClasses = baseType.TypeKind == TypeKind.Class && type.TypeKind == TypeKind.Class;
        if (areClasses)
        {
            CompareClassModifiers(context, baseType, type);
        }

        if (baseType.TypeKind == TypeKind.Struct && type.TypeKind == TypeKind.Struct)
        {
            if (baseType.IsReadOnly != type.IsReadOnly)
            {
                context.Add(ApiDifference._TypeModifierChanged(baseType, type, ApiModifier.ReadOnly, type.IsReadOnly, true), baseType);
            }

            CompareStructFields(context, baseType, type);
            CompareLayout(context, baseType, type);
        }

        if (baseType.IsClosed != type.IsClosed)
        {
            context.Add(ApiDifference._TypeModifierChanged(baseType, type, ApiModifier.Closed, type.IsClosed, true), baseType);
        }

        // A type of another kind has the base types and interfaces of its kind, which says nothing more than that its kind changed.
        if (baseType.TypeKind == type.TypeKind)
        {
            CompareInheritance(context, baseType, type, areClasses);
        }

        if (baseType.EnumUnderlyingType != null && type.EnumUnderlyingType != null && ApiTypeNames.Get(baseType.EnumUnderlyingType) != ApiTypeNames.Get(type.EnumUnderlyingType))
        {
            context.Add(ApiDifference._EnumUnderlyingTypeChanged(baseType, type), baseType);
        }

        if (baseType.IsUnion && type.IsUnion)
        {
            CompareCases(context, baseType, type, baseType.UnionCaseTypes, type.UnionCaseTypes, ApiCaseKind.Union);
        }

        if (baseType.IsClosed && type.IsClosed)
        {
            CompareCases(
                context,
                baseType,
                type,
                baseType.GetClosedDerivedTypeInfo(context.CancellationToken).ClosedDerivedTypes.Cast<ITypeSymbol>(),
                type.GetClosedDerivedTypeInfo(context.CancellationToken).ClosedDerivedTypes.Cast<ITypeSymbol>(),
                ApiCaseKind.Closed);
        }

        if (baseType.IsSerializable != type.IsSerializable)
        {
            context.Add(ApiDifference._SerializableChanged(baseType, type, type.IsSerializable), baseType);
        }

        SignatureComparer.CompareTypeParameters(context, baseType, type, baseType.TypeParameters, type.TypeParameters, false);
        AttributeComparer.Compare(context, baseType, type);
        new MemberComparer(context, baseType, type).Compare();
    }

    private static void CompareClassModifiers(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type)
    {
        if (baseType.IsStatic != type.IsStatic)
        {
            context.Add(ApiDifference._TypeModifierChanged(baseType, type, ApiModifier.Static, type.IsStatic, true), baseType);
            return;
        }

        if (baseType.IsSealed != type.IsSealed)
        {
            // Sealing a class that no class outside of the assembly could derive from changes nothing for them.
            context.Add(ApiDifference._TypeModifierChanged(baseType, type, ApiModifier.Sealed, type.IsSealed, ApiSymbols.CanBeDerivedFromOutside(baseType)), baseType);
        }

        if (baseType.IsAbstract != type.IsAbstract)
        {
            // Making a class abstract that code outside of the assembly could not create changes nothing for it either.
            context.Add(ApiDifference._TypeModifierChanged(baseType, type, ApiModifier.Abstract, type.IsAbstract, ApiSymbols.HasPublicConstructor(baseType)), baseType);
        }
    }

    private static void CompareStructFields(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type)
    {
        if (!HasNonPublicInstanceField(baseType) && HasNonPublicInstanceField(type))
        {
            context.Add(ApiDifference._StructFieldsChanged(baseType, type, StructFieldsChange.FirstNonPublicField), baseType);
        }

        if (baseType.IsUnmanagedType && !type.IsUnmanagedType)
        {
            context.Add(ApiDifference._StructFieldsChanged(baseType, type, StructFieldsChange.BecameManaged), baseType);
        }
    }

    private static bool HasNonPublicInstanceField(INamedTypeSymbol type)
    {
        return GetInstanceFields(type).Any(x => x.DeclaredAccessibility != Accessibility.Public);
    }

    private static IEnumerable<IFieldSymbol> GetInstanceFields(INamedTypeSymbol type)
    {
        return type.GetMembers().OfType<IFieldSymbol>().Where(x => !x.IsStatic);
    }

    private static void CompareLayout(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type)
    {
        var baseLayout = GetLayout(baseType);
        var layout = GetLayout(type);
        if (baseLayout != layout)
        {
            context.Add(ApiDifference._LayoutChanged(baseType, type, baseLayout, layout), baseType);
        }

        if (baseType.TypeLayout.Kind != LayoutKind.Explicit || type.TypeLayout.Kind != LayoutKind.Explicit)
        {
            return;
        }

        foreach (var field in GetInstanceFields(type))
        {
            var baseField = baseType.GetMembers(field.Name).OfType<IFieldSymbol>().FirstOrDefault();
            if (baseField == null)
            {
                continue;
            }

            var baseOffset = ApiSymbols.GetFieldOffset(baseField);
            var offset = ApiSymbols.GetFieldOffset(field);
            if (baseOffset != offset)
            {
                context.Add(ApiDifference._LayoutChanged(baseField, field, $"offset {baseOffset}", $"offset {offset}"), baseField);
            }
        }
    }

    private static string GetLayout(INamedTypeSymbol type)
    {
        // The compiler gives a struct without fields the size one, which is not a size that was asked for.
        var layout = type.TypeLayout;
        var size = layout.Size == 1 && !GetInstanceFields(type).Any() ? 0 : layout.Size;
        return $"{layout.Kind} with packing {layout.PackingSize} and size {size}";
    }

    private static void CompareInheritance(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type, bool areClasses)
    {
        if (areClasses)
        {
            var baseClasses = GetByName(ApiSymbols.GetBaseTypes(baseType));
            var classes = GetByName(ApiSymbols.GetBaseTypes(type));
            foreach (var removedClass in baseClasses.Where(x => !classes.ContainsKey(x.Key)))
            {
                context.Add(ApiDifference._BaseTypeRemoved(type, removedClass.Value), baseType);
            }

            foreach (var addedClass in classes.Where(x => !baseClasses.ContainsKey(x.Key)))
            {
                context.Add(ApiDifference._BaseTypeAdded(type, addedClass.Value), baseType);
            }
        }

        var baseInterfaces = GetByName(ApiSymbols.GetInterfaces(baseType));
        var interfaces = GetByName(ApiSymbols.GetInterfaces(type));
        foreach (var removedInterface in baseInterfaces.Where(x => !interfaces.ContainsKey(x.Key)))
        {
            context.Add(ApiDifference._InterfaceRemoved(type, removedInterface.Value), baseType);
        }

        foreach (var addedInterface in interfaces.Where(x => !baseInterfaces.ContainsKey(x.Key)))
        {
            context.Add(ApiDifference._InterfaceAdded(type, addedInterface.Value), baseType);
        }
    }

    private static void CompareCases(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type, IEnumerable<ITypeSymbol> baseCases, IEnumerable<ITypeSymbol> cases, ApiCaseKind kind)
    {
        var baseCasesByName = GetByName(baseCases);
        var casesByName = GetByName(cases);
        foreach (var removedCase in baseCasesByName.Where(x => !casesByName.ContainsKey(x.Key)))
        {
            context.Add(ApiDifference._CaseRemoved(type, removedCase.Value, kind), baseType);
        }

        foreach (var addedCase in casesByName.Where(x => !baseCasesByName.ContainsKey(x.Key)))
        {
            context.Add(ApiDifference._CaseAdded(type, addedCase.Value, kind), baseType);
        }
    }

    private static SortedDictionary<string, TType> GetByName<TType>(IEnumerable<TType> types)
        where TType : ITypeSymbol
    {
        var typesByName = new SortedDictionary<string, TType>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            typesByName.TryAdd(ApiTypeNames.Get(type), type);
        }

        return typesByName;
    }
}
