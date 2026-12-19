// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeBuildRequest.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System.Collections.Immutable;

/// <summary>
/// A design-time build of a project for each of its target frameworks.
/// </summary>
/// <param name="ProjectFilePath">The full path of the project file.</param>
/// <param name="GlobalProperties">The global properties of the build.</param>
public sealed record DesignTimeBuildRequest(string ProjectFilePath, ImmutableSortedDictionary<string, string> GlobalProperties);
