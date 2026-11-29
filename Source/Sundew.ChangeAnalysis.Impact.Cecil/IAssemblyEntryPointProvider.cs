// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IAssemblyEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Generic;
using Mono.Cecil;

/// <summary>
/// Interface for implementing the discovery of a kind of entry point in a compiled assembly, such as the tests of a test framework.
/// It is the counterpart of <see cref="EntryPoints.IEntryPointProvider"/> for an index that is read from an assembly:
/// it finds the entry points by their metadata, and the entry point provider of the same kind creates them from the index.
/// </summary>
public interface IAssemblyEntryPointProvider
{
    /// <summary>
    /// Gets the name that identifies the kind of entry point of this provider in an index, which is that of the entry point provider that reads it.
    /// </summary>
    string Kind { get; }

    /// <summary>
    /// Gets the entry points that the specified assembly declares.
    /// </summary>
    /// <param name="assembly">The assembly. <see cref="AssemblyIndexer.GetDeclaredTypes(AssemblyDefinition)"/> gives the types that its sources declare.</param>
    /// <param name="referencedProjects">The assemblies of the projects of the code base that the project of the assembly references,
    /// for what runs for an entry point without being part of its assembly. They are the ones the assembly refers to and the ones the build says the project references.</param>
    /// <returns>The entry points of the assembly, none when it has no entry points of the kind the provider knows.</returns>
    IEnumerable<AssemblyEntryPoint> GetEntryPoints(AssemblyDefinition assembly, IReadOnlyList<AssemblyDefinition> referencedProjects);
}
