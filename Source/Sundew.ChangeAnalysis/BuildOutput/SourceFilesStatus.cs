// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceFilesStatus.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// What is known about the source files of a project of a build output.
/// </summary>
public enum SourceFilesStatus
{
    /// <summary>
    /// The debug information of the assembly names source files that exist.
    /// </summary>
    Known,

    /// <summary>
    /// The assembly has no debug information, so what its source files are is not known.
    /// </summary>
    NoDebugInformation,

    /// <summary>
    /// The debug information of the assembly names no source file that exists, so what its source files are is not known.
    /// </summary>
    NoneExist,

    /// <summary>
    /// The assembly of the project is not in the build output.
    /// </summary>
    NoAssembly,
}
