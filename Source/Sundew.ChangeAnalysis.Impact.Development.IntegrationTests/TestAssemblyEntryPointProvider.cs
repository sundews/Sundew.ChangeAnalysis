// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestAssemblyEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// Finds the methods of an assembly that have the EntryPoint attribute: what <see cref="TestEntryPointProvider"/> finds in a compilation.
/// </summary>
/// <param name="dependsOnContainingType">A value indicating whether an entry point depends on the type that declares it.</param>
internal sealed class TestAssemblyEntryPointProvider(bool dependsOnContainingType = false) : IAssemblyEntryPointProvider
{
    private const string EntryPointAttributeName = "EntryPointAttribute";
    private const char ArityPrefix = '`';

    public string Kind => "Test";

    public IEnumerable<AssemblyEntryPoint> GetEntryPoints(AssemblyDefinition assembly, IReadOnlyList<AssemblyDefinition> referencedProjects)
    {
        foreach (var type in GetTypes(assembly.MainModule.Types))
        {
            foreach (var method in type.Methods)
            {
                if (method.HasCustomAttributes && method.CustomAttributes.Any(x => x.AttributeType.Name == EntryPointAttributeName))
                {
                    yield return new AssemblyEntryPoint($"{type.Name.Split(ArityPrefix)[0]}.{method.Name}", [], method, dependsOnContainingType ? [type] : []);
                }
            }
        }
    }

    private static IEnumerable<TypeDefinition> GetTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var type in types)
        {
            yield return type;
            foreach (var nestedType in GetTypes(type.NestedTypes))
            {
                yield return nestedType;
            }
        }
    }
}
