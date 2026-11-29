// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SignatureComparer.cs" company="Sundews">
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
/// Compares the parameters and the type parameters of a type or member to the ones of the base, position by position.
/// </summary>
internal static class SignatureComparer
{
    private const string ClassConstraint = "class";
    private const string StructConstraint = "struct";
    private const string UnmanagedConstraint = "unmanaged";
    private const string ConstructorConstraint = "new()";

    /// <summary>
    /// Compares parameters whose types are the same, which is what parameters of members with the same id are.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="baseParameters">The parameters of the base.</param>
    /// <param name="parameters">The parameters.</param>
    /// <param name="compareNames">Whether code that uses the member can name its parameters.</param>
    /// <param name="canBeOverridden">Whether types outside of the assembly could override or implement the member.</param>
    public static void CompareParameters(ComparisonContext context, ImmutableArray<IParameterSymbol> baseParameters, ImmutableArray<IParameterSymbol> parameters, bool compareNames, bool canBeOverridden)
    {
        for (var index = 0; index < baseParameters.Length && index < parameters.Length; index++)
        {
            var baseParameter = baseParameters[index];
            var parameter = parameters[index];
            if (baseParameter.RefKind != parameter.RefKind)
            {
                context.Add(ApiDifference._ParameterRefKindChanged(baseParameter, parameter, canBeOverridden), baseParameter);
            }
            else if (baseParameter.ScopedKind != parameter.ScopedKind)
            {
                // An out parameter is scoped without saying so, which is why the scope is only compared for parameters that are passed in the same way.
                context.Add(ApiDifference._ParameterScopeChanged(baseParameter, parameter), baseParameter);
            }

            if (compareNames && baseParameter.Name != parameter.Name)
            {
                context.Add(ApiDifference._ParameterRenamed(baseParameter, parameter), baseParameter);
            }

            if (baseParameter.HasExplicitDefaultValue != parameter.HasExplicitDefaultValue)
            {
                context.Add(ApiDifference._ParameterDefaultValueChanged(baseParameter, parameter, parameter.HasExplicitDefaultValue ? DefaultValueChange.Added : DefaultValueChange.Removed), baseParameter);
            }
            else if (baseParameter.HasExplicitDefaultValue && ApiNames.FormatConstant(baseParameter.ExplicitDefaultValue) != ApiNames.FormatConstant(parameter.ExplicitDefaultValue))
            {
                context.Add(ApiDifference._ParameterDefaultValueChanged(baseParameter, parameter, DefaultValueChange.Changed), baseParameter);
            }

            if (baseParameter.IsParams != parameter.IsParams)
            {
                context.Add(ApiDifference._ParamsChanged(baseParameter, parameter, parameter.IsParams), baseParameter);
            }

            if (ApiTypeNames.Get(baseParameter.Type) == ApiTypeNames.Get(parameter.Type))
            {
                if (ApiTypeNames.Get(baseParameter.Type, ApiTypeNames.Parts.TupleNames) != ApiTypeNames.Get(parameter.Type, ApiTypeNames.Parts.TupleNames))
                {
                    context.Add(ApiDifference._TupleNamesChanged(baseParameter, parameter), baseParameter);
                }

                NullabilityComparer.Compare(
                    context,
                    baseParameter,
                    parameter,
                    baseParameter.Type,
                    parameter.Type,
                    baseParameter.NullableAnnotation,
                    parameter.NullableAnnotation,
                    canBeOverridden ? NullabilityComparer.Position.Both : NullabilityComparer.GetPosition(parameter.RefKind),
                    baseParameter.GetAttributes(),
                    parameter.GetAttributes());
            }

            AttributeComparer.Compare(context, baseParameter, parameter);
        }
    }

    /// <summary>
    /// Compares the type parameters of a type or method to the ones of the base, when there are as many.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="baseOwner">The type or method of the base.</param>
    /// <param name="owner">The type or method.</param>
    /// <param name="baseTypeParameters">The type parameters of the base.</param>
    /// <param name="typeParameters">The type parameters.</param>
    /// <param name="canBeOverridden">Whether the type parameters are those of a method that types outside of the assembly could override or implement.</param>
    public static void CompareTypeParameters(
        ComparisonContext context,
        ISymbol baseOwner,
        ISymbol owner,
        ImmutableArray<ITypeParameterSymbol> baseTypeParameters,
        ImmutableArray<ITypeParameterSymbol> typeParameters,
        bool canBeOverridden)
    {
        if (baseTypeParameters.Length != typeParameters.Length)
        {
            return;
        }

        // A type parameter can be renamed freely, so that the type parameters are in another order only shows when they kept their names.
        var baseNames = baseTypeParameters.Select(x => x.Name).ToList();
        var names = typeParameters.Select(x => x.Name).ToList();
        if (!baseNames.SequenceEqual(names, StringComparer.Ordinal) && baseNames.Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            context.Add(ApiDifference._TypeParametersChanged(baseOwner, owner), baseOwner);
        }

        for (var index = 0; index < typeParameters.Length; index++)
        {
            var baseTypeParameter = baseTypeParameters[index];
            var typeParameter = typeParameters[index];
            if (baseTypeParameter.Variance != typeParameter.Variance)
            {
                context.Add(ApiDifference._VarianceChanged(baseTypeParameter, typeParameter), baseTypeParameter);
            }

            // A constraint that was added can refuse a type argument that was allowed. Allowing ref structs is the opposite of a constraint.
            var baseConstraints = GetConstraints(baseTypeParameter);
            var constraints = GetConstraints(typeParameter);
            var isTightened = constraints.Except(baseConstraints).Any() || (baseTypeParameter.AllowsRefLikeType && !typeParameter.AllowsRefLikeType);
            var isLoosened = baseConstraints.Except(constraints).Any() || (!baseTypeParameter.AllowsRefLikeType && typeParameter.AllowsRefLikeType);
            if (isTightened || isLoosened)
            {
                context.Add(ApiDifference._ConstraintsChanged(baseTypeParameter, typeParameter, isTightened, canBeOverridden), baseTypeParameter);
            }

            NullabilityComparer.CompareConstraints(context, baseTypeParameter, typeParameter);
        }
    }

    private static HashSet<string> GetConstraints(ITypeParameterSymbol typeParameter)
    {
        var constraints = new HashSet<string>(StringComparer.Ordinal);
        if (typeParameter.HasReferenceTypeConstraint)
        {
            constraints.Add(ClassConstraint);
        }

        if (typeParameter.HasValueTypeConstraint)
        {
            constraints.Add(StructConstraint);
        }

        if (typeParameter.HasUnmanagedTypeConstraint)
        {
            constraints.Add(UnmanagedConstraint);
        }

        if (typeParameter.HasConstructorConstraint)
        {
            constraints.Add(ConstructorConstraint);
        }

        foreach (var constraintType in typeParameter.ConstraintTypes)
        {
            constraints.Add(ApiTypeNames.Get(constraintType));
        }

        return constraints;
    }
}
