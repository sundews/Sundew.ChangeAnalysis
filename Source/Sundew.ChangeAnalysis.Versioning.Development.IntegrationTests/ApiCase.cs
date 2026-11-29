// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiCase.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// A change of the public API as a pair of sources, with the findings that comparing them gives.
/// Each pair is compared twice, as the compilations of the sources and as the assemblies that are built from them, and both have to give the findings.
/// </summary>
/// <param name="Name">The name of the case, which says what changes.</param>
/// <param name="Before">The source of the base.</param>
/// <param name="After">The source after the change.</param>
/// <param name="Expected">The findings, each as the id of its rule and the id of its symbol.</param>
public sealed record ApiCase(string Name, string Before, string After, params string[] Expected)
{
    /// <summary>
    /// Gets the findings that the comparison of the assemblies gives, for a case where that is not what the comparison of the compilations gives.
    /// An assembly does not tell everything that the sources do, and what it tells differently is said here, so that it is known and stays as it is.
    /// </summary>
    public string[]? FromAssemblies { get; init; }

    /// <summary>
    /// Gets the name of the case, which is how a test shows it.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString()
    {
        return this.Name;
    }
}
