// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

/// <summary>
/// Compares two versions of an assembly: what identifies them, and which of their types were removed, added or are in both.
/// </summary>
internal static class AssemblyComparer
{
    public static void Compare(ComparisonContext context, IAssemblySymbol baseAssembly, IAssemblySymbol assembly)
    {
        if (!string.Equals(baseAssembly.Name, assembly.Name, StringComparison.OrdinalIgnoreCase))
        {
            context.Add(ApiDifference._AssemblyRenamed(baseAssembly, assembly), baseAssembly);
        }

        if (!baseAssembly.Identity.PublicKeyToken.SequenceEqual(assembly.Identity.PublicKeyToken))
        {
            context.Add(ApiDifference._StrongNameChanged(baseAssembly, assembly), baseAssembly);
        }

        var unresolvedBaseTypes = new HashSet<string>(StringComparer.Ordinal);
        var unresolvedTypes = new HashSet<string>(StringComparer.Ordinal);
        var baseTypes = ApiSymbols.GetTypes(baseAssembly, unresolvedBaseTypes);
        var types = ApiSymbols.GetTypes(assembly, unresolvedTypes);
        var removedTypes = new List<INamedTypeSymbol>();
        var addedTypes = new List<INamedTypeSymbol>();

        // The types that are not compared member by member, because the difference of the type says it all. Their nested types are not looked at either.
        var settledTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in baseTypes.Keys.Union(types.Keys).Order(StringComparer.Ordinal))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            baseTypes.TryGetValue(id, out var baseType);
            types.TryGetValue(id, out var type);
            var containingType = (baseType ?? type!).ContainingType;
            if ((containingType != null && settledTypes.Contains(containingType.GetDocumentationCommentId() ?? string.Empty)) || IsUnresolved(id, baseType == null ? unresolvedBaseTypes : unresolvedTypes))
            {
                settledTypes.Add(id);
                continue;
            }

            var baseVisibility = baseType == null ? ApiVisibility.NotVisible : ApiSymbols.GetVisibility(baseType, type?.ContainingType);
            var visibility = type == null ? ApiVisibility.NotVisible : ApiSymbols.GetVisibility(type, baseType?.ContainingType);
            if (baseVisibility != ApiVisibility.NotVisible)
            {
                if (type == null)
                {
                    removedTypes.Add(baseType!);
                    settledTypes.Add(id);
                }
                else if (visibility == ApiVisibility.NotVisible)
                {
                    context.Add(ApiDifference._VisibilityReduced(baseType!, type, baseVisibility, visibility), baseType);
                    settledTypes.Add(id);
                }
                else
                {
                    TypeComparer.Compare(context, baseType!, type, baseVisibility, visibility);
                }
            }
            else if (visibility != ApiVisibility.NotVisible)
            {
                if (baseType != null)
                {
                    context.Add(ApiDifference._VisibilityExpanded(baseType, type!, false), baseType);
                }
                else
                {
                    addedTypes.Add(type!);
                }

                settledTypes.Add(id);
            }
        }

        PairTypesOfOtherArity(context, removedTypes, addedTypes);
        foreach (var removedType in removedTypes)
        {
            context.Add(ApiDifference._TypeRemoved(removedType), removedType);
        }

        foreach (var addedType in addedTypes)
        {
            context.Add(ApiDifference._TypeAdded(addedType), null);
            AddCasesOfMarkedTypes(context, addedType, baseTypes);
        }
    }

    private static bool IsUnresolved(string id, HashSet<string> unresolvedTypes)
    {
        // A type that is forwarded to an assembly that is not among the references, or a type that is nested in one: it is there, and nothing more is known.
        return unresolvedTypes.Count > 0 && unresolvedTypes.Any(x => id == x || (id.StartsWith(x, StringComparison.Ordinal) && id.Length > x.Length && id[x.Length] == '.'));
    }

    private static void PairTypesOfOtherArity(ComparisonContext context, List<INamedTypeSymbol> removedTypes, List<INamedTypeSymbol> addedTypes)
    {
        // The number of type parameters is part of the id of a type, so a type that got or lost one shows up as removed and added.
        // When a single type of a name was removed and a single one added, they are taken to be the same type.
        foreach (var removedOfName in removedTypes.ToLookup(GetQualifiedName, StringComparer.Ordinal))
        {
            var addedOfName = addedTypes.Where(x => GetQualifiedName(x) == removedOfName.Key).ToList();
            if (removedOfName.Count() != 1 || addedOfName.Count != 1)
            {
                continue;
            }

            var removedType = removedOfName.First();
            removedTypes.Remove(removedType);
            addedTypes.Remove(addedOfName[0]);
            context.Add(ApiDifference._TypeParametersChanged(removedType, addedOfName[0]), removedType);
        }
    }

    private static string GetQualifiedName(INamedTypeSymbol type)
    {
        return $"{type.ContainingSymbol?.ToDisplayString()}.{type.Name}";
    }

    private static void AddCasesOfMarkedTypes(ComparisonContext context, INamedTypeSymbol addedType, Dictionary<string, INamedTypeSymbol> baseTypes)
    {
        // A type that is added is a new case of each type of the base that it derives from or implements and that an attribute marks as exhaustive.
        foreach (var markedType in ApiSymbols.GetBaseTypes(addedType).Concat(addedType.AllInterfaces))
        {
            var id = markedType.OriginalDefinition.GetDocumentationCommentId();
            if (id != null && baseTypes.TryGetValue(id, out var baseType) && ApiAttributes.IsExhaustive(baseType, context.Options))
            {
                context.Add(ApiDifference._CaseAdded(markedType.OriginalDefinition, addedType, ApiCaseKind.Marked), baseType);
            }
        }
    }
}
