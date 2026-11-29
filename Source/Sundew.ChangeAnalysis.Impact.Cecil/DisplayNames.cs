// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DisplayNames.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Mono.Cecil;

/// <summary>
/// Creates the names that present the types and members of an assembly the way they are written in C#:
/// with the namespace, the containing types and the parameter types, such as <c>Shop.PriceCalculator.GetPrice(decimal, int)</c>.
/// </summary>
internal static class DisplayNames
{
    private const string SystemNamespace = "System";
    private const string NullableName = "Nullable`1";
    private const string ValueTupleName = "ValueTuple`";
    private const string ConstructorName = ".ctor";
    private const string StaticConstructorName = ".cctor";
    private const string FinalizerName = "Finalize";
    private const string OperatorPrefix = "op_";
    private const string CheckedPrefix = "Checked";
    private const string ImplicitConversionName = "Implicit";
    private const string ExplicitConversionName = "Explicit";
    private const string IndexerName = "this";
    private const string ParamArrayAttributeName = "ParamArrayAttribute";
    private const string ParamCollectionAttributeName = "ParamCollectionAttribute";
    private const string IsReadOnlyAttributeName = "IsReadOnlyAttribute";
    private const char ArityPrefix = '`';

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["Boolean"] = "bool",
        ["Byte"] = "byte",
        ["SByte"] = "sbyte",
        ["Int16"] = "short",
        ["UInt16"] = "ushort",
        ["Int32"] = "int",
        ["UInt32"] = "uint",
        ["Int64"] = "long",
        ["UInt64"] = "ulong",
        ["IntPtr"] = "nint",
        ["UIntPtr"] = "nuint",
        ["Single"] = "float",
        ["Double"] = "double",
        ["Decimal"] = "decimal",
        ["Char"] = "char",
        ["String"] = "string",
        ["Object"] = "object",
        ["Void"] = "void",
    };

    // The tokens that the operators are declared with, by the names an assembly has for them.
    private static readonly Dictionary<string, string> Operators = new(StringComparer.Ordinal)
    {
        ["Addition"] = "+",
        ["UnaryPlus"] = "+",
        ["Subtraction"] = "-",
        ["UnaryNegation"] = "-",
        ["Multiply"] = "*",
        ["Division"] = "/",
        ["Modulus"] = "%",
        ["BitwiseAnd"] = "&",
        ["BitwiseOr"] = "|",
        ["ExclusiveOr"] = "^",
        ["LeftShift"] = "<<",
        ["RightShift"] = ">>",
        ["UnsignedRightShift"] = ">>>",
        ["Equality"] = "==",
        ["Inequality"] = "!=",
        ["LessThan"] = "<",
        ["GreaterThan"] = ">",
        ["LessThanOrEqual"] = "<=",
        ["GreaterThanOrEqual"] = ">=",
        ["LogicalNot"] = "!",
        ["OnesComplement"] = "~",
        ["Increment"] = "++",
        ["Decrement"] = "--",
        ["True"] = "true",
        ["False"] = "false",
    };

    /// <summary>
    /// Gets the name of the specified type with its namespace, the types that contain it and its type parameters.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The name, such as <c>Shop.Repository&lt;T&gt;</c>.</returns>
    public static string GetName(TypeDefinition type)
    {
        var builder = new StringBuilder();
        AppendNamedType(builder, type, null);
        return builder.ToString();
    }

    /// <summary>
    /// Gets the name of the specified method with its type and the types of its parameters.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>The name, such as <c>Shop.PriceCalculator.GetPrice(decimal, int)</c>.</returns>
    public static string GetName(MethodDefinition method)
    {
        var builder = new StringBuilder();
        AppendNamedType(builder, method.DeclaringType, null);
        builder.Append('.');
        AppendMethodName(builder, method);
        if (method.HasGenericParameters)
        {
            builder.Append('<').AppendJoin(", ", method.GenericParameters.Select(x => x.Name)).Append('>');
        }

        builder.Append('(');
        AppendParameters(builder, method.Parameters);
        return builder.Append(')').ToString();
    }

    /// <summary>
    /// Gets the name of the specified property with its type, and for an indexer the types of its parameters.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <returns>The name, such as <c>Shop.Order.Total</c> or <c>Shop.Order.this[int]</c>.</returns>
    public static string GetName(PropertyDefinition property)
    {
        var builder = new StringBuilder();
        AppendNamedType(builder, property.DeclaringType, null);
        builder.Append('.');
        if (!property.HasParameters)
        {
            return builder.Append(property.Name).ToString();
        }

        // An explicit implementation of an indexer has the name of the interface in front of its own.
        var interfaceLength = property.Name.LastIndexOf('.') + 1;
        builder.Append(property.Name, 0, interfaceLength).Append(IndexerName).Append('[');
        AppendParameters(builder, property.Parameters);
        return builder.Append(']').ToString();
    }

    /// <summary>
    /// Gets the name of the specified field or event with its type.
    /// </summary>
    /// <param name="member">The field or the event.</param>
    /// <returns>The name, such as <c>Shop.Order.Changed</c>.</returns>
    public static string GetName(IMemberDefinition member)
    {
        var builder = new StringBuilder();
        AppendNamedType(builder, member.DeclaringType, null);
        return builder.Append('.').Append(member.Name).ToString();
    }

    private static void AppendMethodName(StringBuilder builder, MethodDefinition method)
    {
        var name = method.Name;
        if (name is ConstructorName or StaticConstructorName)
        {
            builder.Append(GetWrittenName(method.DeclaringType.Name));
        }
        else if (name == FinalizerName && method.IsVirtual && !method.IsNewSlot && !method.HasParameters)
        {
            builder.Append('~').Append(GetWrittenName(method.DeclaringType.Name));
        }
        else if (method.IsSpecialName && method.IsStatic && name.StartsWith(OperatorPrefix, StringComparison.Ordinal))
        {
            AppendOperatorName(builder, method, name.Substring(OperatorPrefix.Length));
        }
        else
        {
            builder.Append(name);
        }
    }

    private static void AppendOperatorName(StringBuilder builder, MethodDefinition method, string operatorName)
    {
        var isChecked = operatorName.StartsWith(CheckedPrefix, StringComparison.Ordinal);
        var name = isChecked ? operatorName.Substring(CheckedPrefix.Length) : operatorName;
        var checkedKeyword = isChecked ? "checked " : string.Empty;
        if (name is ImplicitConversionName or ExplicitConversionName)
        {
            builder.Append(name == ImplicitConversionName ? "implicit" : "explicit").Append(" operator ").Append(checkedKeyword);
            AppendType(builder, method.ReturnType);
        }
        else if (Operators.TryGetValue(name, out var token))
        {
            builder.Append("operator ").Append(checkedKeyword).Append(token);
        }
        else
        {
            builder.Append(method.Name);
        }
    }

    private static void AppendParameters(StringBuilder builder, IList<ParameterDefinition> parameters)
    {
        for (var index = 0; index < parameters.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            var parameter = parameters[index];
            if (parameter.ParameterType is ByReferenceType)
            {
                builder.Append(parameter.IsOut ? "out " : HasAttribute(parameter, IsReadOnlyAttributeName) ? "in " : "ref ");
            }
            else if (HasAttribute(parameter, ParamArrayAttributeName) || HasAttribute(parameter, ParamCollectionAttributeName))
            {
                builder.Append("params ");
            }

            AppendType(builder, parameter.ParameterType);
        }
    }

    private static bool HasAttribute(ICustomAttributeProvider attributeProvider, string attributeName)
    {
        return attributeProvider.HasCustomAttributes && attributeProvider.CustomAttributes.Any(x => x.AttributeType.Name == attributeName);
    }

    private static void AppendType(StringBuilder builder, TypeReference type)
    {
        switch (type)
        {
            case GenericParameter genericParameter:
                builder.Append(genericParameter.Name);
                break;
            case PointerType pointerType:
                AppendType(builder, pointerType.ElementType);
                builder.Append('*');
                break;
            case ArrayType arrayType:
                AppendType(builder, arrayType.ElementType);
                builder.Append('[').Append(',', arrayType.Rank - 1).Append(']');
                break;
            case GenericInstanceType genericInstanceType:
                AppendGenericInstance(builder, genericInstanceType);
                break;
            case FunctionPointerType:
                builder.Append("delegate*");
                break;
            case TypeSpecification typeSpecification:
                // How a parameter is passed is written in front of its type, and a modifier is not written at all.
                AppendType(builder, typeSpecification.ElementType);
                break;
            default:
                AppendNamedType(builder, type, null);
                break;
        }
    }

    private static void AppendGenericInstance(StringBuilder builder, GenericInstanceType genericInstanceType)
    {
        var elementType = genericInstanceType.ElementType;
        var arguments = genericInstanceType.GenericArguments;
        if (elementType.Namespace == SystemNamespace && elementType.DeclaringType == null)
        {
            if (elementType.Name == NullableName && arguments.Count == 1)
            {
                AppendType(builder, arguments[0]);
                builder.Append('?');
                return;
            }

            if (elementType.Name.StartsWith(ValueTupleName, StringComparison.Ordinal) && arguments.Count > 1)
            {
                builder.Append('(');
                for (var index = 0; index < arguments.Count; index++)
                {
                    if (index > 0)
                    {
                        builder.Append(", ");
                    }

                    AppendType(builder, arguments[index]);
                }

                builder.Append(')');
                return;
            }
        }

        AppendNamedType(builder, elementType, arguments);
    }

    private static void AppendNamedType(StringBuilder builder, TypeReference type, IList<TypeReference>? arguments)
    {
        if (type.DeclaringType == null && type.Namespace == SystemNamespace && Keywords.TryGetValue(type.Name, out var keyword))
        {
            builder.Append(keyword);
            return;
        }

        // The type parameters are listed for all the types that contain the type, and each type is written with its own.
        var types = new List<TypeReference>();
        for (var current = type; current != null; current = current.DeclaringType)
        {
            types.Add(current);
        }

        types.Reverse();
        if (!string.IsNullOrEmpty(types[0].Namespace))
        {
            builder.Append(types[0].Namespace).Append('.');
        }

        var parameterIndex = 0;
        for (var index = 0; index < types.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('.');
            }

            var name = types[index].Name;
            var arity = GetArity(name);
            builder.Append(GetWrittenName(name));
            if (arity == 0)
            {
                continue;
            }

            builder.Append('<');
            for (var parameter = 0; parameter < arity; parameter++, parameterIndex++)
            {
                if (parameter > 0)
                {
                    builder.Append(", ");
                }

                if (arguments != null && parameterIndex < arguments.Count)
                {
                    AppendType(builder, arguments[parameterIndex]);
                }
                else if (parameterIndex < type.GenericParameters.Count)
                {
                    builder.Append(type.GenericParameters[parameterIndex].Name);
                }
            }

            builder.Append('>');
        }
    }

    private static int GetArity(string name)
    {
        var arityIndex = name.LastIndexOf(ArityPrefix);
        return arityIndex >= 0 && int.TryParse(name.AsSpan(arityIndex + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var arity) ? arity : 0;
    }

    private static string GetWrittenName(string name)
    {
        var arityIndex = name.LastIndexOf(ArityPrefix);
        return arityIndex < 0 ? name : name.Substring(0, arityIndex);
    }
}
