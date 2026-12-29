// --------------------------------------------------------------------------------------------------------------------
// <copyright file="UnitApi.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System.Collections.Immutable;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The assembly of a target framework of a project, compiled in memory from its design-time build, or why it could not be.
/// </summary>
/// <param name="Unit">The target framework of the project.</param>
public closed partial record UnitApi(DesignTimeUnit Unit)
{
    /// <summary>
    /// Gets what tells about the source generators that did not run, for the target framework and the projects that it references, also as source generators, because a build does not run them either: they were built for a newer compiler than the one of the build.
    /// </summary>
    public ValueArray<string> SkippedGenerators { get; init; } = ValueArray<string>.Empty;

    /// <summary>
    /// The assembly was compiled, with the source generators of the project.
    /// </summary>
    /// <param name="Unit">The target framework of the project.</param>
    /// <param name="Image">The metadata of the assembly, with its private members and without the bodies of its methods.</param>
    /// <param name="Generators">The source generators that ran, by the names of their types.</param>
    public sealed partial record Predicted(DesignTimeUnit Unit, ImmutableArray<byte> Image, ValueArray<string> Generators) : UnitApi(Unit)
    {
        /// <summary>
        /// Gets the metadata of the assemblies of the projects that it references, also through others, which are not built: the types of its API that come from them are read from them.
        /// </summary>
        public ValueArray<Packaging.PackageAssembly> References { get; init; } = ValueArray<Packaging.PackageAssembly>.Empty;
    }

    /// <summary>
    /// The assembly could not be compiled as a build would compile it, such as when a source generator could not be loaded or failed.
    /// </summary>
    /// <param name="Unit">The target framework of the project.</param>
    /// <param name="Reason">Why.</param>
    public sealed partial record NotPredicted(DesignTimeUnit Unit, string Reason) : UnitApi(Unit);
}
