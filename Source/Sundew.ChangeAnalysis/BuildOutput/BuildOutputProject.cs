// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildOutputProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// A project whose assembly is in a build output, such as the output directory of a test project.
/// </summary>
/// <param name="AssemblyName">The name of the assembly, which is what other assemblies refer to it by.</param>
/// <param name="AssemblyFilePath">The full path of the assembly, or <c>null</c> when it is not in the build output.</param>
/// <param name="ProjectFilePath">The path of the project file, or <c>null</c> when it is not known.</param>
/// <param name="DebugInformation">The debug information of the assembly, with the paths of its source files as they are on disk.
/// It names no source file unless <paramref name="SourceFiles"/> is <see cref="SourceFilesStatus.Known"/>.</param>
/// <param name="SourceFiles">What is known about the source files of the project.</param>
public sealed record BuildOutputProject(string AssemblyName, string? AssemblyFilePath, string? ProjectFilePath, DebugInformation DebugInformation, SourceFilesStatus SourceFiles);
