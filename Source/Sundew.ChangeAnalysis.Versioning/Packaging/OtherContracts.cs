// --------------------------------------------------------------------------------------------------------------------
// <copyright file="OtherContracts.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;

/// <summary>
/// The contracts that a package can have besides the public API of its assemblies, which the comparison does not see.
/// </summary>
[Flags]
public enum OtherContracts
{
    /// <summary>
    /// The package has no other contract.
    /// </summary>
    None = 0,

    /// <summary>
    /// The package is a .NET tool, whose contract is its command line.
    /// </summary>
    CommandLine = 1,

    /// <summary>
    /// The package has MSBuild files, whose contract is their properties, items and targets.
    /// </summary>
    MSBuild = 2,

    /// <summary>
    /// The package has analyzers or source generators, whose contract is their diagnostics and the code they generate.
    /// </summary>
    Analyzers = 4,
}
