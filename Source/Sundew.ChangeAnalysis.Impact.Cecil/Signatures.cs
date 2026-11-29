// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Signatures.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using Mono.Cecil;

/// <summary>
/// Compares the parameters of a method with those of the interface member or the base member it may implement,
/// which tells the overloads of a name apart.
/// </summary>
internal static class Signatures
{
    /// <summary>
    /// Gets a value indicating whether the specified method has the parameters that the specified abstraction has for it.
    /// </summary>
    /// <param name="method">The method that may implement the abstraction.</param>
    /// <param name="abstraction">The interface member or the base member.</param>
    /// <param name="abstractionType">The interface or the base type as the type of the method constructs it, which says what the type parameters of the abstraction are for the method.</param>
    /// <param name="isExact"><c>true</c>, when the type parameters of the method and the abstraction are known to be the same ones or to be given by the abstraction type.
    /// Otherwise a type parameter can be any type, which takes more methods for an implementation than there are.</param>
    /// <returns><c>true</c>, if the parameters are the same, otherwise <c>false</c>.</returns>
    public static bool HasParametersOf(IMethodSignature method, IMethodSignature abstraction, GenericInstanceType? abstractionType, bool isExact)
    {
        if (method.Parameters.Count != abstraction.Parameters.Count)
        {
            return false;
        }

        for (var index = 0; index < method.Parameters.Count; index++)
        {
            var type = method.Parameters[index].ParameterType;
            var typeOfAbstraction = abstraction.Parameters[index].ParameterType;
            if (!(isExact ? IsSame(type, typeOfAbstraction, abstractionType) : CanBe(type, typeOfAbstraction)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSame(TypeReference type, TypeReference typeOfAbstraction, GenericInstanceType? abstractionType)
    {
        type = RemoveModifiers(type);
        typeOfAbstraction = RemoveModifiers(typeOfAbstraction);
        switch (typeOfAbstraction)
        {
            case GenericParameter { Type: GenericParameterType.Type } typeParameter when abstractionType != null && typeParameter.Position < abstractionType.GenericArguments.Count:
                // The type of the method says what it constructs the abstraction from.
                return IsSame(type, abstractionType.GenericArguments[typeParameter.Position], null);
            case GenericParameter typeParameter:
                return type is GenericParameter other && other.Type == typeParameter.Type && other.Position == typeParameter.Position;
            case ArrayType arrayOfAbstraction:
                return type is ArrayType array && array.Rank == arrayOfAbstraction.Rank && IsSame(array.ElementType, arrayOfAbstraction.ElementType, abstractionType);
            case ByReferenceType referenceOfAbstraction:
                return type is ByReferenceType reference && IsSame(reference.ElementType, referenceOfAbstraction.ElementType, abstractionType);
            case PointerType pointerOfAbstraction:
                return type is PointerType pointer && IsSame(pointer.ElementType, pointerOfAbstraction.ElementType, abstractionType);
            case GenericInstanceType instanceOfAbstraction:
                if (type is not GenericInstanceType instance
                    || instance.ElementType.FullName != instanceOfAbstraction.ElementType.FullName
                    || instance.GenericArguments.Count != instanceOfAbstraction.GenericArguments.Count)
                {
                    return false;
                }

                for (var index = 0; index < instance.GenericArguments.Count; index++)
                {
                    if (!IsSame(instance.GenericArguments[index], instanceOfAbstraction.GenericArguments[index], abstractionType))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return type is not (TypeSpecification or GenericParameter) && type.FullName == typeOfAbstraction.FullName;
        }
    }

    private static bool CanBe(TypeReference type, TypeReference typeOfAbstraction)
    {
        type = RemoveModifiers(type);
        typeOfAbstraction = RemoveModifiers(typeOfAbstraction);
        if (type is GenericParameter || typeOfAbstraction is GenericParameter)
        {
            return true;
        }

        switch (typeOfAbstraction)
        {
            case ArrayType arrayOfAbstraction:
                return type is ArrayType array && array.Rank == arrayOfAbstraction.Rank && CanBe(array.ElementType, arrayOfAbstraction.ElementType);
            case ByReferenceType referenceOfAbstraction:
                return type is ByReferenceType reference && CanBe(reference.ElementType, referenceOfAbstraction.ElementType);
            case PointerType pointerOfAbstraction:
                return type is PointerType pointer && CanBe(pointer.ElementType, pointerOfAbstraction.ElementType);
            case GenericInstanceType instanceOfAbstraction:
                if (type is not GenericInstanceType instance
                    || instance.ElementType.FullName != instanceOfAbstraction.ElementType.FullName
                    || instance.GenericArguments.Count != instanceOfAbstraction.GenericArguments.Count)
                {
                    return false;
                }

                for (var index = 0; index < instance.GenericArguments.Count; index++)
                {
                    if (!CanBe(instance.GenericArguments[index], instanceOfAbstraction.GenericArguments[index]))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return type is not TypeSpecification && type.FullName == typeOfAbstraction.FullName;
        }
    }

    private static TypeReference RemoveModifiers(TypeReference type)
    {
        // A modifier says how a parameter is passed, such as that it is read-only, and not what its type is.
        while (type is IModifierType modifierType)
        {
            type = modifierType.ElementType;
        }

        return type;
    }
}
