// --------------------------------------------------------------------------------------------------------------------
// <copyright file="NullabilityComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

/// <summary>
/// Compares what a member, a parameter or a type parameter says about null to what the base says: the nullable annotations of its type
/// and the attributes that say when a value is null. A change is tightened when code that was free of nullable warnings can get one.
/// </summary>
internal static class NullabilityComparer
{
    private const char AnnotatedMark = '?';
    private const char NotAnnotatedMark = '!';

    /// <summary>
    /// The direction a value goes in, seen from the code that uses the symbol.
    /// </summary>
    public enum Position
    {
        /// <summary>
        /// The code gives the value: a parameter that is passed by value or as in.
        /// </summary>
        Input,

        /// <summary>
        /// The code gets the value: a return value, an out parameter or a property that can only be read.
        /// </summary>
        Output,

        /// <summary>
        /// The code gives and gets the value: a ref parameter, a field, or a property that can be read and written.
        /// </summary>
        Both,
    }

    public static Position GetPosition(RefKind refKind)
    {
        return refKind switch
        {
            RefKind.Out => Position.Output,
            RefKind.Ref => Position.Both,
            _ => Position.Input,
        };
    }

    public static void Compare(
        ComparisonContext context,
        ISymbol baseSymbol,
        ISymbol symbol,
        ITypeSymbol baseType,
        ITypeSymbol type,
        NullableAnnotation baseAnnotation,
        NullableAnnotation annotation,
        Position position,
        ImmutableArray<AttributeData> baseAttributes,
        ImmutableArray<AttributeData> attributes)
    {
        // A value type is never null: a nullable value type is another type.
        var change = Combine(
            type.IsValueType ? null : CompareAnnotation(baseAnnotation, annotation, position),
            CompareNestedAnnotations(baseType, type),
            CompareFlowAttributes(baseAttributes, attributes));
        if (change != null)
        {
            context.Add(ApiDifference._NullabilityChanged(baseSymbol, symbol, change.Value), baseSymbol);
        }
    }

    public static void CompareConstraints(ComparisonContext context, ITypeParameterSymbol baseTypeParameter, ITypeParameterSymbol typeParameter)
    {
        NullabilityChange? notNullChange = baseTypeParameter.HasNotNullConstraint == typeParameter.HasNotNullConstraint
            ? null
            : typeParameter.HasNotNullConstraint ? NullabilityChange.Tightened : NullabilityChange.Loosened;

        // A class constraint that is annotated accepts a nullable type argument, which makes it an input.
        var classChange = baseTypeParameter.HasReferenceTypeConstraint && typeParameter.HasReferenceTypeConstraint
            ? CompareAnnotation(baseTypeParameter.ReferenceTypeConstraintNullableAnnotation, typeParameter.ReferenceTypeConstraintNullableAnnotation, Position.Input)
            : null;
        NullabilityChange? typesChange = null;
        var baseConstraintTypes = baseTypeParameter.ConstraintTypes.ToLookup(x => ApiTypeNames.Get(x), StringComparer.Ordinal);
        foreach (var constraintType in typeParameter.ConstraintTypes)
        {
            var baseConstraintType = baseConstraintTypes[ApiTypeNames.Get(constraintType)].FirstOrDefault();
            if (baseConstraintType == null)
            {
                continue;
            }

            var baseName = ApiTypeNames.Get(baseConstraintType, ApiTypeNames.Parts.Nullability);
            var name = ApiTypeNames.Get(constraintType, ApiTypeNames.Parts.Nullability);
            if (baseName != name)
            {
                typesChange = Combine(typesChange, !HasAnnotations(baseName) ? NullabilityChange.AnnotationsAdded : HasAnnotations(name) ? NullabilityChange.Tightened : NullabilityChange.Loosened);
            }
        }

        var change = Combine(notNullChange, classChange, typesChange);
        if (change != null)
        {
            context.Add(ApiDifference._NullabilityChanged(baseTypeParameter, typeParameter, change.Value), baseTypeParameter);
        }
    }

    private static NullabilityChange? CompareAnnotation(NullableAnnotation baseAnnotation, NullableAnnotation annotation, Position position)
    {
        if (baseAnnotation == annotation)
        {
            return null;
        }

        if (baseAnnotation == NullableAnnotation.None)
        {
            return NullabilityChange.AnnotationsAdded;
        }

        if (annotation == NullableAnnotation.None)
        {
            return NullabilityChange.Loosened;
        }

        // A value that the code gives may be null from now on, or no longer. For a value that it gets it is the other way around,
        // and for one that it gives and gets either change can give a warning.
        var isNullable = annotation == NullableAnnotation.Annotated;
        return position switch
        {
            Position.Input => isNullable ? NullabilityChange.Loosened : NullabilityChange.Tightened,
            Position.Output => isNullable ? NullabilityChange.Tightened : NullabilityChange.Loosened,
            _ => NullabilityChange.Tightened,
        };
    }

    private static NullabilityChange? CompareNestedAnnotations(ITypeSymbol baseType, ITypeSymbol type)
    {
        // The annotations inside of a type, such as the one of a type argument. A type with other annotations is not the same type to the compiler,
        // so such a change can give a warning whatever its direction.
        var baseName = ApiTypeNames.Get(baseType.WithNullableAnnotation(NullableAnnotation.None), ApiTypeNames.Parts.Nullability);
        var name = ApiTypeNames.Get(type.WithNullableAnnotation(NullableAnnotation.None), ApiTypeNames.Parts.Nullability);
        if (baseName == name)
        {
            return null;
        }

        if (!HasAnnotations(baseName))
        {
            return NullabilityChange.AnnotationsAdded;
        }

        return HasAnnotations(name) ? NullabilityChange.Tightened : NullabilityChange.Loosened;
    }

    private static bool HasAnnotations(string typeName)
    {
        return typeName.Contains(AnnotatedMark) || typeName.Contains(NotAnnotatedMark);
    }

    private static NullabilityChange? CompareFlowAttributes(ImmutableArray<AttributeData> baseAttributes, ImmutableArray<AttributeData> attributes)
    {
        var baseFlowAttributes = GetFlowAttributes(baseAttributes);
        var flowAttributes = GetFlowAttributes(attributes);
        NullabilityChange? change = null;
        foreach (var (name, isPromise) in ApiAttributes.NullableFlowAttributes)
        {
            baseFlowAttributes.TryGetValue(name, out var baseText);
            flowAttributes.TryGetValue(name, out var text);
            if (baseText == text)
            {
                continue;
            }

            // A promise that is added can only take warnings away, and one that is removed or says something else can give new ones.
            NullabilityChange attributeChange;
            if (baseText == null)
            {
                attributeChange = isPromise ? NullabilityChange.Loosened : NullabilityChange.Tightened;
            }
            else if (text == null)
            {
                attributeChange = isPromise ? NullabilityChange.Tightened : NullabilityChange.Loosened;
            }
            else
            {
                attributeChange = NullabilityChange.Tightened;
            }

            change = Combine(change, attributeChange);
        }

        return change;
    }

    private static Dictionary<string, string> GetFlowAttributes(ImmutableArray<AttributeData> attributes)
    {
        return ApiAttributes.GetAttributes(attributes)
            .Where(x => ApiAttributes.NullableFlowAttributes.ContainsKey(x.Name))
            .GroupBy(x => x.Name, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => string.Join(";", x.Select(attribute => attribute.Text).Order(StringComparer.Ordinal)), StringComparer.Ordinal);
    }

    private static NullabilityChange? Combine(params NullabilityChange?[] changes)
    {
        // The change that matters most is the one that can give a new warning.
        if (changes.Contains(NullabilityChange.Tightened))
        {
            return NullabilityChange.Tightened;
        }

        if (changes.Contains(NullabilityChange.Loosened))
        {
            return NullabilityChange.Loosened;
        }

        return changes.Contains(NullabilityChange.AnnotationsAdded) ? NullabilityChange.AnnotationsAdded : null;
    }
}
