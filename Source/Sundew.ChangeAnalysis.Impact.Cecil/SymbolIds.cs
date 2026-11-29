// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SymbolIds.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Mono.Cecil;
using Mono.Collections.Generic;

/// <summary>
/// Creates the ids of the members of an assembly: their documentation comment ids, as the compiler gives them to the symbols they were compiled from.
/// An id is made from a reference as well as from a definition, so that a member of an assembly that cannot be loaded still has its id.
/// </summary>
internal static class SymbolIds
{
    private const string ImplicitConversionName = "op_Implicit";
    private const string ExplicitConversionName = "op_Explicit";
    private const string CheckedExplicitConversionName = "op_CheckedExplicit";
    private const char ArityPrefix = '`';

    /// <summary>
    /// Gets the name of the assembly that declares the specified type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The name of the assembly.</returns>
    public static string GetAssemblyName(TypeReference type)
    {
        return type.GetElementType().Scope switch
        {
            AssemblyNameReference assemblyNameReference => assemblyNameReference.Name,
            ModuleDefinition moduleDefinition => moduleDefinition.Assembly?.Name.Name ?? string.Empty,
            _ => type.Module?.Assembly?.Name.Name ?? string.Empty,
        };
    }

    public static string GetTypeId(TypeReference type)
    {
        var builder = new StringBuilder("T:");
        AppendTypeName(builder, type.GetElementType());
        return builder.ToString();
    }

    public static string GetMethodId(MethodReference method)
    {
        var builder = new StringBuilder("M:");
        AppendTypeName(builder, method.DeclaringType.GetElementType());
        builder.Append('.');
        AppendEscapedName(builder, method.Name);
        if (method.HasGenericParameters)
        {
            builder.Append("``").Append(method.GenericParameters.Count.ToString(CultureInfo.InvariantCulture));
        }

        AppendParameters(builder, method.Parameters);
        if (method.Name is ImplicitConversionName or ExplicitConversionName or CheckedExplicitConversionName)
        {
            builder.Append('~');
            AppendSignatureType(builder, method.ReturnType);
        }

        return builder.ToString();
    }

    public static string GetPropertyId(TypeReference declaringType, string name, IEnumerable<TypeReference> parameterTypes)
    {
        var builder = new StringBuilder("P:");
        AppendTypeName(builder, declaringType.GetElementType());
        builder.Append('.');
        AppendEscapedName(builder, name);
        var isFirst = true;
        foreach (var parameterType in parameterTypes)
        {
            builder.Append(isFirst ? '(' : ',');
            AppendSignatureType(builder, parameterType);
            isFirst = false;
        }

        if (!isFirst)
        {
            builder.Append(')');
        }

        return builder.ToString();
    }

    public static string GetEventId(TypeReference declaringType, string name)
    {
        var builder = new StringBuilder("E:");
        AppendTypeName(builder, declaringType.GetElementType());
        builder.Append('.');
        AppendEscapedName(builder, name);
        return builder.ToString();
    }

    public static string GetFieldId(TypeReference declaringType, string name)
    {
        var builder = new StringBuilder("F:");
        AppendTypeName(builder, declaringType.GetElementType());
        builder.Append('.').Append(name);
        return builder.ToString();
    }

    private static void AppendTypeName(StringBuilder builder, TypeReference type)
    {
        // The id of a type has its metadata name: the types that contain it separated by dots, each with its own number of type parameters.
        if (type.DeclaringType != null)
        {
            AppendTypeName(builder, type.DeclaringType);
            builder.Append('.');
        }
        else if (!string.IsNullOrEmpty(type.Namespace))
        {
            builder.Append(type.Namespace).Append('.');
        }

        builder.Append(type.Name);
    }

    private static void AppendEscapedName(StringBuilder builder, string name)
    {
        // The name of an explicit implementation contains the name of the interface, whose dots and brackets would be taken for parts of the id.
        var start = builder.Length;
        builder.Append(name);
        builder.Replace('.', '#', start, name.Length).Replace('<', '{', start, name.Length).Replace('>', '}', start, name.Length);
    }

    private static void AppendParameters(StringBuilder builder, Collection<ParameterDefinition> parameters)
    {
        if (parameters.Count == 0)
        {
            return;
        }

        builder.Append('(');
        for (var index = 0; index < parameters.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            AppendSignatureType(builder, parameters[index].ParameterType);
        }

        builder.Append(')');
    }

    private static void AppendSignatureType(StringBuilder builder, TypeReference type)
    {
        switch (type)
        {
            case GenericParameter genericParameter:
                builder.Append(genericParameter.Type == GenericParameterType.Method ? "``" : "`").Append(genericParameter.Position.ToString(CultureInfo.InvariantCulture));
                break;
            case ByReferenceType byReferenceType:
                AppendSignatureType(builder, byReferenceType.ElementType);
                builder.Append('@');
                break;
            case PointerType pointerType:
                AppendSignatureType(builder, pointerType.ElementType);
                builder.Append('*');
                break;
            case ArrayType arrayType:
                AppendSignatureType(builder, arrayType.ElementType);
                if (arrayType.IsVector)
                {
                    builder.Append("[]");
                }
                else
                {
                    builder.Append("[0:");
                    for (var dimension = 1; dimension < arrayType.Rank; dimension++)
                    {
                        builder.Append(",0:");
                    }

                    builder.Append(']');
                }

                break;
            case GenericInstanceType genericInstanceType:
                AppendGenericInstance(builder, genericInstanceType);
                break;
            case FunctionPointerType:
                builder.Append("System.IntPtr");
                break;
            case TypeSpecification typeSpecification:
                // A modifier, such as the one of a parameter that is passed by read-only reference, is not part of an id.
                AppendSignatureType(builder, typeSpecification.ElementType);
                break;
            default:
                AppendTypeName(builder, type);
                break;
        }
    }

    private static void AppendGenericInstance(StringBuilder builder, GenericInstanceType genericInstanceType)
    {
        // The type arguments are listed for all the types that contain the type, and an id has them with the type they belong to.
        var types = new List<TypeReference>();
        for (var type = genericInstanceType.ElementType; type != null; type = type.DeclaringType)
        {
            types.Add(type);
        }

        types.Reverse();
        if (!string.IsNullOrEmpty(types[0].Namespace))
        {
            builder.Append(types[0].Namespace).Append('.');
        }

        var argumentIndex = 0;
        for (var index = 0; index < types.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('.');
            }

            var name = types[index].Name;
            var arityIndex = name.LastIndexOf(ArityPrefix);
            if (arityIndex < 0 || !int.TryParse(name.AsSpan(arityIndex + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var arity))
            {
                builder.Append(name);
                continue;
            }

            builder.Append(name, 0, arityIndex).Append('{');
            for (var argument = 0; argument < arity && argumentIndex < genericInstanceType.GenericArguments.Count; argument++)
            {
                if (argument > 0)
                {
                    builder.Append(',');
                }

                AppendSignatureType(builder, genericInstanceType.GenericArguments[argumentIndex++]);
            }

            builder.Append('}');
        }
    }
}
