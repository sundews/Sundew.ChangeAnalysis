// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SampleSymbols.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// Where a sample package has the debug information of an assembly.
/// </summary>
public enum SampleSymbols
{
    /// <summary>
    /// In the symbol package beside the package, as a build on a build server packs it.
    /// </summary>
    SymbolPackage,

    /// <summary>
    /// As a .pdb file beside the assembly in the package.
    /// </summary>
    Packed,

    /// <summary>
    /// In the assembly itself.
    /// </summary>
    Embedded,

    /// <summary>
    /// Nowhere.
    /// </summary>
    None,
}
