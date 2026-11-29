// --------------------------------------------------------------------------------------------------------------------
// <copyright file="FromAssemblies.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

/// <summary>
/// What the analysis of the assemblies of a code base gives, for a test where that is not what the analysis of its compilations gives.
/// An assembly does not tell everything that the sources do, and what it tells differently is said here, so that it is known and stays as it is.
/// </summary>
/// <param name="ImpactedEntryPoints">The names of the entry points that are impacted according to the assemblies.</param>
internal sealed record FromAssemblies(params string[] ImpactedEntryPoints);
