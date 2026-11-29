// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

/// <summary>
/// A project of a code base that is loaded from its assemblies: the assembly that was compiled from it.
/// </summary>
/// <param name="AssemblyName">The name of the assembly of the project.</param>
/// <param name="ProjectFilePath">The path of the project file, if it is known. An assembly does not say which project it was compiled from,
/// so without it the project file is taken to be the one in the directory above most of the source files of the assembly.</param>
public sealed record AssemblyProject(string AssemblyName, string? ProjectFilePath = null);
