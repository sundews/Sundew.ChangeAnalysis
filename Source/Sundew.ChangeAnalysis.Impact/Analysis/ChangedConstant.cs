// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangedConstant.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A constant or a member of an enum that a change affects, of a project whose index does not say what uses it:
/// the compiler replaced it by its value wherever it is used, so its assembly has no reference to it.
/// </summary>
/// <param name="Name">The name of the constant.</param>
/// <param name="Type">The node of the type that declares the constant.</param>
/// <param name="TypeName">The name of that type as it is written: without its namespace, the types that contain it and its type parameters.</param>
/// <param name="AssemblyName">The name of the assembly that declares the constant.</param>
/// <param name="Nodes">The nodes that stand for the constant, which what uses the constant depends on.</param>
internal sealed record ChangedConstant(string Name, int Type, string TypeName, string AssemblyName, IReadOnlyList<int> Nodes)
{
    private const char NestedTypeSeparator = '+';
    private const char NamespaceSeparator = '.';
    private const char ArityPrefix = '`';

    /// <summary>
    /// Creates the changed constant of the specified declaration.
    /// </summary>
    /// <param name="declaration">The declaration of the constant.</param>
    /// <param name="project">The project of the file of the declaration.</param>
    /// <param name="namedDeclarationFinder">Finds the type that declares the constant.</param>
    /// <param name="nodes">The nodes that stand for the constant.</param>
    /// <returns>The changed constant, or <c>null</c> when the assembly has nothing that it could be related to.</returns>
    public static ChangedConstant? TryCreate(SourceDeclaration declaration, MergedProject project, NamedDeclarationFinder namedDeclarationFinder, IReadOnlyList<int> nodes)
    {
        if (declaration.ContainerMetadataName == null || nodes.Count == 0)
        {
            return null;
        }

        var assemblyName = project.Source.AssemblyName;
        var type = namedDeclarationFinder.FindDeclaredType(assemblyName, declaration.ContainerMetadataName, out _);
        return type == CodeBaseModel.NoNode ? null : new ChangedConstant(declaration.Name, type, GetWrittenName(declaration.ContainerMetadataName), assemblyName, nodes);
    }

    private static string GetWrittenName(string metadataName)
    {
        var start = metadataName.LastIndexOfAny([NestedTypeSeparator, NamespaceSeparator]) + 1;
        var arityIndex = metadataName.IndexOf(ArityPrefix, start);
        return arityIndex < 0 ? metadataName.Substring(start) : metadataName.Substring(start, arityIndex - start);
    }
}
