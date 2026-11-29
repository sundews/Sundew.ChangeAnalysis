// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactCause.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

/// <summary>
/// The reason a symbol is impacted. In the path from an entry point to a change, the cause of a step tells how its symbol leads to the symbol of the next step.
/// </summary>
public closed partial record ImpactCause
{
    /// <summary>
    /// The symbol is affected by a change itself. It ends a path.
    /// </summary>
    /// <param name="Change">The way the change affects the symbol.</param>
    /// <param name="FilePath">The path of the changed file.</param>
    public sealed partial record Changed(SymbolChangeKind Change, string FilePath) : ImpactCause;

    /// <summary>
    /// The symbol references the next symbol: it calls it, reads or writes it, creates it, derives from it or uses it as a type.
    /// </summary>
    public sealed partial record Reference : ImpactCause;

    /// <summary>
    /// The symbol is an abstraction, an interface member or a member that can be overridden, and the next symbol implements or overrides it.
    /// Code that calls the abstraction may end up in any of its implementations.
    /// </summary>
    public sealed partial record Implementation : ImpactCause;

    /// <summary>
    /// The symbol is a type or a project, and the next symbol is a member of it that runs without being called by the code of the code base:
    /// a constructor, a finalizer, an instance field or property with an initializer, a module initializer
    /// or the implementation of a member that is declared outside of the code base, such as <c>Dispose</c> or <c>ToString</c>.
    /// </summary>
    public sealed partial record Member : ImpactCause;

    /// <summary>
    /// The symbol is an entry point and the next symbol is one that it depends on according to its <see cref="EntryPoints.IEntryPointProvider"/>,
    /// or the project that declares it.
    /// </summary>
    public sealed partial record Dependency : ImpactCause;
}
