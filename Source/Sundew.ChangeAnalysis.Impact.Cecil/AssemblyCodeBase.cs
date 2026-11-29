// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyCodeBase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// A code base that was loaded from its assemblies.
/// </summary>
/// <param name="CodeBaseIndex">The code base: the index of each project, as it was read from the assembly of the project.</param>
/// <param name="Diagnostics">What was found about the assemblies that makes the analysis less precise: a project without debug information does not say
/// which source files it was compiled from, so a change of a source file in its directory impacts the project as a whole.</param>
/// <param name="RootAssemblyName">The name of the assembly of the project that was built, which references all the others: the one that was given,
/// or the one whose dependencies file is in the directory. It is <c>null</c> when that is not known.</param>
public sealed record AssemblyCodeBase(CodeBaseIndex CodeBaseIndex, ValueArray<string> Diagnostics, string? RootAssemblyName);
