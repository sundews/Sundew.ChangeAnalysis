// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Compares the public API of two versions of an assembly and tells for each difference which rule it falls under.
/// The public API is what code outside of the assembly can use: public types and their public and protected members,
/// where a protected member counts only when its type can be derived from outside of the assembly. What is internal never counts.
/// The versions are compared as Roslyn symbols, so each can be an assembly that was built or the assembly of a compilation of sources.
/// </summary>
public static class ApiComparer
{
    /// <summary>
    /// Compares the public API of an assembly to the one of its base.
    /// Types and members are matched by their documentation comment ids and compared part by part:
    /// accessibility, modifiers, base types, signatures, constraints, nullability, constant values and attributes.
    /// </summary>
    /// <param name="baseAssembly">The assembly as consumers have it: the last release.</param>
    /// <param name="assembly">The assembly to compare to the base.</param>
    /// <param name="options">The options, or <c>null</c> for the default options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The differences with their rules.</returns>
    /// <remarks>
    /// An assembly that was built tells a member that became internal from one that was removed only when its compilation imports all members:
    /// <c>CSharpCompilationOptions.WithMetadataImportOptions(MetadataImportOptions.All)</c>. Without it such a member counts as removed, which is the same level.
    /// </remarks>
    public static ApiComparison Compare(IAssemblySymbol baseAssembly, IAssemblySymbol assembly, ApiComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        var context = new ComparisonContext(options ?? ApiComparisonOptions.Default, cancellationToken);
        AssemblyComparer.Compare(context, baseAssembly, assembly);
        return new ApiComparison(context.Differences.Select(x => new Finding(VersioningRules.GetRule(x), x)).ToValueArray());
    }
}
