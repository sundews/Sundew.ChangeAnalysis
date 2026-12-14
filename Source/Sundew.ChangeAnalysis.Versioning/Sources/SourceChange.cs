// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A change of the sources of a package, with the rule that it falls under as long as the public API shows no difference for it:
/// a changed declaration, a file whose declarations did not change, or a project or build file.
/// </summary>
/// <param name="Rule">The rule.</param>
/// <param name="Subject">What the change is about: the name of a declaration, or the path of a file relative to the root of the repository.</param>
/// <param name="Message">The message that describes the change.</param>
/// <param name="Assembly">The file name of the assembly whose sources changed, or <c>null</c> for a file that the package packs.</param>
/// <param name="Frameworks">The frameworks of the assembly that the change applies to, as short names, or none when the change applies to all of them.</param>
/// <param name="Location">Where the change is.</param>
/// <param name="DeclarationChange">The change of the declaration, or <c>null</c> for a change of a file as a whole.</param>
public sealed record SourceChange(VersioningRule Rule, string Subject, string Message, string? Assembly, ValueArray<string> Frameworks, SourceLocation Location, DeclarationChange? DeclarationChange)
{
    /// <summary>
    /// Gets the level of the change, which is the level of its rule.
    /// </summary>
    public ChangeLevel Level => this.Rule.Level;

    /// <summary>
    /// Gets a value indicating whether the declaration of the change is the only one of its file, before and after the change, with its name and as many parameters,
    /// so that a finding of the public API with as many parameters of types that the text does not tell, such as an alias, is about it.
    /// </summary>
    public bool IsSoleOverload { get; init; }
}
