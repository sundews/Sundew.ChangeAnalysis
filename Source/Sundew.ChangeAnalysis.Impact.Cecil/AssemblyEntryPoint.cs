// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyEntryPoint.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System.Collections.Immutable;
using Mono.Cecil;

/// <summary>
/// An entry point as an <see cref="IAssemblyEntryPointProvider"/> found it in an assembly, together with the members that decide whether it is impacted.
/// </summary>
/// <param name="Name">The name that presents the entry point.</param>
/// <param name="Values">The values that make up the entry point besides its symbol and its name, as the provider that reads it from an index expects them.</param>
/// <param name="Method">The method that is the entry point, such as the test method. The entry point is impacted when this method is.</param>
/// <param name="Dependencies">The types and members the entry point depends on without referencing them in code. The entry point is impacted when one of them is.</param>
public sealed record AssemblyEntryPoint(string Name, ImmutableArray<string> Values, MethodDefinition Method, ImmutableArray<IMemberDefinition> Dependencies);
