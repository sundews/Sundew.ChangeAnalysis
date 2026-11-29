// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IEntryPointProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.EntryPoints;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;

/// <summary>
/// Interface for implementing the discovery of a kind of entry point, such as the tests of a test framework.
/// It is what keeps the impact analysis independent of what the entry points of a code base are.
/// The entry points of a project are part of its index, so a provider also says how its entry points are stored in an index and how they are created from it again:
/// an index that was read from an assembly has the entry points that were found in the assembly, and the provider of their kind creates them.
/// </summary>
public interface IEntryPointProvider
{
    /// <summary>
    /// Gets the name that identifies the kind of entry point of this provider in an index, such as <c>TUnit</c>.
    /// </summary>
    string Kind { get; }

    /// <summary>
    /// Gets the entry points that the specified project declares.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entry points of the project, none when the project has no entry points of the kind the provider knows.</returns>
    IEnumerable<EntryPointDeclaration> GetEntryPoints(CodeProject project, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the values that make up the specified entry point besides its symbol and its name, so that it can be stored in an index.
    /// </summary>
    /// <param name="entryPoint">An entry point that this provider found.</param>
    /// <returns>The values, in the order that <see cref="Create"/> expects them.</returns>
    ImmutableArray<string> GetValues(EntryPoint entryPoint);

    /// <summary>
    /// Creates an entry point of the kind of this provider from what an index stores about it.
    /// </summary>
    /// <param name="symbol">The id of the symbol that is the entry point.</param>
    /// <param name="name">The name that presents the entry point.</param>
    /// <param name="values">The values that <see cref="GetValues"/> returned for the entry point.</param>
    /// <returns>The entry point, or <c>null</c> when the values are not those of an entry point of this provider.</returns>
    EntryPoint? Create(SymbolId symbol, string name, ImmutableArray<string> values);
}
