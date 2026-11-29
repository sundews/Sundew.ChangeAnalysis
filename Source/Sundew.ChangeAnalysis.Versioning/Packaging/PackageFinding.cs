// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageFinding.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// A difference between two versions of a package, with the rule that it falls under.
/// The same difference for several frameworks is one finding.
/// </summary>
/// <param name="Rule">The rule.</param>
/// <param name="Subject">What the finding is about: the documentation comment id of a symbol, as <see cref="Finding.SymbolId"/> gives it,
/// or a framework, an assembly, a dependency, a file or an element of the metadata.</param>
/// <param name="Message">The message that describes the difference.</param>
/// <param name="Assembly">The file name of the assembly that the difference is in, or <c>null</c> for a difference of the package.</param>
/// <param name="Frameworks">The frameworks of the code that the difference applies to, as short names, or none for a difference that applies to every framework.</param>
/// <param name="Location">Where the difference is in the sources, when the changes of the sources say so, or <c>null</c>.</param>
public sealed record PackageFinding(VersioningRule Rule, string Subject, string Message, string? Assembly, ValueArray<string> Frameworks, SourceLocation? Location = null)
{
    /// <summary>
    /// Gets the level of the finding, which is the level of its rule.
    /// </summary>
    public ChangeLevel Level => this.Rule.Level;
}
