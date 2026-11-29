// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiReferences.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

/// <summary>
/// Finds the assemblies whose types are in the public API of an assembly: in the signatures of its visible types and members, and as types that it forwards.
/// </summary>
internal static class ApiReferences
{
    /// <summary>
    /// Gets the names of the other assemblies whose types are in the public API of an assembly.
    /// A type whose assembly is not among the references still names its assembly.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The names of the assemblies.</returns>
    public static ISet<string> GetAssemblyNames(IAssemblySymbol assembly)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in ApiSymbols.GetTypes(assembly, new HashSet<string>(StringComparer.Ordinal)).Values)
        {
            if (ApiSymbols.GetVisibility(type) == ApiVisibility.NotVisible)
            {
                continue;
            }

            // A forwarded type is in the API of the assembly that forwards it.
            Add(type, names);
            Add(type.BaseType, names);
            foreach (var @interface in type.Interfaces)
            {
                Add(@interface, names);
            }

            AddConstraints(type.TypeParameters, names);
            foreach (var member in ApiSymbols.GetMembers(type).Values)
            {
                if (ApiSymbols.GetVisibility(member) == ApiVisibility.NotVisible)
                {
                    continue;
                }

                switch (member)
                {
                    case IMethodSymbol method:
                        Add(method.ReturnType, names);
                        AddParameters(method.Parameters, names);
                        AddConstraints(method.TypeParameters, names);
                        break;
                    case IPropertySymbol property:
                        Add(property.Type, names);
                        AddParameters(property.Parameters, names);
                        break;
                    case IFieldSymbol field:
                        Add(field.Type, names);
                        break;
                    case IEventSymbol @event:
                        Add(@event.Type, names);
                        break;
                }
            }
        }

        names.Remove(assembly.Name);
        return names;
    }

    private static void AddParameters(IEnumerable<IParameterSymbol> parameters, HashSet<string> names)
    {
        foreach (var parameter in parameters)
        {
            Add(parameter.Type, names);
        }
    }

    private static void AddConstraints(IEnumerable<ITypeParameterSymbol> typeParameters, HashSet<string> names)
    {
        foreach (var typeParameter in typeParameters)
        {
            foreach (var constraintType in typeParameter.ConstraintTypes)
            {
                Add(constraintType, names);
            }
        }
    }

    private static void Add(ITypeSymbol? type, HashSet<string> names)
    {
        switch (type)
        {
            case INamedTypeSymbol namedType:
                if (namedType.ContainingAssembly is { } containingAssembly)
                {
                    names.Add(containingAssembly.Name);
                }

                foreach (var typeArgument in namedType.TypeArguments)
                {
                    Add(typeArgument, names);
                }

                break;
            case IArrayTypeSymbol arrayType:
                Add(arrayType.ElementType, names);
                break;
            case IPointerTypeSymbol pointerType:
                Add(pointerType.PointedAtType, names);
                break;
            case IFunctionPointerTypeSymbol functionPointerType:
                Add(functionPointerType.Signature.ReturnType, names);
                AddParameters(functionPointerType.Signature.Parameters, names);
                break;
        }
    }
}
