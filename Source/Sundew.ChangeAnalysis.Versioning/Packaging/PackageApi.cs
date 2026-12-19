// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageApi.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Where the assemblies of a package come from, which tells whether its public API can be compared.
/// </summary>
public closed partial record PackageApi
{
    /// <summary>
    /// The assemblies were read from a package that a build packed: the default.
    /// </summary>
    public sealed partial record Assemblies : PackageApi;

    /// <summary>
    /// The assemblies were compiled in memory from the projects of the package before a build, with the arguments that MSBuild gives the compiler, see <see cref="DesignTime.DesignTimeCompiler"/>.
    /// They have the public API of the assemblies that a build of the projects writes. A package without assemblies that code compiles against, such as a .NET tool or one that only brings others, has it without compiling.
    /// </summary>
    public sealed partial record Predicted : PackageApi;

    /// <summary>
    /// The package was made from its projects, and its assemblies could not be compiled, so its public API is not compared.
    /// </summary>
    /// <param name="Reason">Why they could not be compiled.</param>
    public sealed partial record NotPredicted(string Reason) : PackageApi;

    /// <summary>
    /// The package was made from its projects without compiling them, so it has no assemblies and its public API is not compared, such as a package of the base of the changes.
    /// </summary>
    public sealed partial record NotCompiled : PackageApi;
}
