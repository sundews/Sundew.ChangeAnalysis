// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAllRuleKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

/// <summary>
/// What an <see cref="ImpactAllRule"/> matches.
/// </summary>
internal enum ImpactAllRuleKind
{
    /// <summary>
    /// A changed file whose path, relative to the root of the repository, matches a glob, such as <c>Source/Directory.Build.props</c> or <c>eng/**</c>.
    /// </summary>
    Path,

    /// <summary>
    /// A changed file of a project, given by the name of its assembly or project file, or by the path of its project file relative to the root of the repository.
    /// </summary>
    Project,

    /// <summary>
    /// A changed declaration whose qualified name is in a namespace, or in one below it, or matches a pattern with <c>*</c>.
    /// </summary>
    Namespace,

    /// <summary>
    /// A changed file that is not a C# source, which cannot be related to declarations.
    /// </summary>
    Unanalyzed,
}
