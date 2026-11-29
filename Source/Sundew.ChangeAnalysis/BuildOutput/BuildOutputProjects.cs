// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildOutputProjects.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// The projects of a build output.
/// </summary>
/// <param name="Projects">The projects, in the order they were found.</param>
/// <param name="RootAssemblyName">The name of the assembly of the project that was built, which references the others, or <c>null</c> when the build output does not say which it is.</param>
public sealed record BuildOutputProjects(ValueArray<BuildOutputProject> Projects, string? RootAssemblyName);
