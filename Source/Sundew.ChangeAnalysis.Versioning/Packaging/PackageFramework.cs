// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageFramework.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// A target framework of a package, with the assemblies that code for that framework compiles against.
/// </summary>
/// <param name="Framework">The framework.</param>
/// <param name="Assemblies">The assemblies, none when the package supports the framework without assemblies.</param>
public sealed record PackageFramework(NuGetFramework Framework, ValueArray<PackageAssembly> Assemblies)
{
    /// <summary>
    /// Gets the short name of the framework, such as <c>net10.0</c>.
    /// </summary>
    public string Name => this.Framework.GetShortFolderName();

    /// <summary>
    /// Gets the assemblies that the assemblies of the framework were compiled against, besides those of the dependencies, which are not packed: for a package that was compiled from its project
    /// before a build, those of the projects of the repository that it references, which are not built yet, so that the types of its API that come from them are known.
    /// They are looked for before the assemblies of the dependencies.
    /// </summary>
    public ValueArray<PackageAssembly> ReferencedAssemblies { get; init; } = ValueArray<PackageAssembly>.Empty;
}
