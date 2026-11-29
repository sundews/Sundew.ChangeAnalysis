// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiTypeNames.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

/// <summary>
/// Names types so that the types of two versions of an assembly can be compared: two types are the same when their names are.
/// A type parameter is named by its position, so that renaming it changes nothing.
/// The nullable annotations and the names of tuple elements are only part of a name when they are asked for,
/// which is how a change of either is told from a change of the type.
/// </summary>
internal static class ApiTypeNames
{
    private const string Dynamic = "dynamic";

    /// <summary>
    /// The parts of a type name that are optional.
    /// </summary>
    [Flags]
    public enum Parts
    {
        /// <summary>
        /// The type only.
        /// </summary>
        None = 0,

        /// <summary>
        /// The nullable annotations: a question mark for a type that is annotated, an exclamation mark for one that is not, and nothing where there are no annotations.
        /// </summary>
        Nullability = 1,

        /// <summary>
        /// The names of the elements of tuples.
        /// </summary>
        TupleNames = 2,
    }

    public static string Get(ITypeSymbol type, Parts parts = Parts.None)
    {
        var builder = new StringBuilder();
        Append(builder, type, parts);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, ITypeSymbol type, Parts parts)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                Append(builder, array.ElementType, parts);
                builder.Append('[').Append(',', array.Rank - 1).Append(']');
                break;
            case IPointerTypeSymbol pointer:
                Append(builder, pointer.PointedAtType, parts);
                builder.Append('*');
                break;
            case IFunctionPointerTypeSymbol functionPointer:
                builder.Append("delegate*<");
                foreach (var parameter in functionPointer.Signature.Parameters)
                {
                    builder.Append(parameter.RefKind).Append(' ');
                    Append(builder, parameter.Type, parts);
                    builder.Append(',');
                }

                builder.Append(functionPointer.Signature.RefKind).Append(' ');
                Append(builder, functionPointer.Signature.ReturnType, parts);
                builder.Append('>');
                break;
            case ITypeParameterSymbol typeParameter:
                builder.Append(typeParameter.TypeParameterKind == TypeParameterKind.Method ? "``" : "`").Append(GetPosition(typeParameter));
                break;
            case IDynamicTypeSymbol:
                builder.Append(Dynamic);
                break;
            case INamedTypeSymbol namedType:
                AppendNamedType(builder, namedType, parts);
                break;
            default:
                builder.Append(type.ToDisplayString());
                break;
        }

        if ((parts & Parts.Nullability) != 0 && !type.IsValueType && type is not IPointerTypeSymbol and not IFunctionPointerTypeSymbol)
        {
            switch (type.NullableAnnotation)
            {
                case NullableAnnotation.Annotated:
                    builder.Append('?');
                    break;
                case NullableAnnotation.NotAnnotated:
                    builder.Append('!');
                    break;
            }
        }
    }

    private static void AppendNamedType(StringBuilder builder, INamedTypeSymbol type, Parts parts)
    {
        if (type.ContainingType != null)
        {
            AppendNamedType(builder, type.ContainingType, parts);
            builder.Append('.');
        }
        else if (type.ContainingNamespace is { IsGlobalNamespace: false } containingNamespace)
        {
            builder.Append(containingNamespace.ToDisplayString()).Append('.');
        }

        builder.Append(type.Name);
        if (type.TypeArguments.Length > 0)
        {
            builder.Append('<');
            for (var index = 0; index < type.TypeArguments.Length; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                Append(builder, type.TypeArguments[index], parts);
            }

            builder.Append('>');
        }

        // The names are not part of the type: (int Sum, int Count) and (int, int) are both System.ValueTuple<int, int>.
        if ((parts & Parts.TupleNames) != 0 && type.IsTupleType && type.TupleElements.Any(x => x.IsExplicitlyNamedTupleElement))
        {
            builder.Append('{').AppendJoin(',', type.TupleElements.Select(x => x.IsExplicitlyNamedTupleElement ? x.Name : string.Empty)).Append('}');
        }
    }

    private static int GetPosition(ITypeParameterSymbol typeParameter)
    {
        // As in a documentation comment id, the type parameters of a nested type are counted on from those of the types that contain it.
        var position = typeParameter.Ordinal;
        for (var containingType = typeParameter.DeclaringType?.ContainingType; containingType != null; containingType = containingType.ContainingType)
        {
            position += containingType.Arity;
        }

        return position;
    }
}
