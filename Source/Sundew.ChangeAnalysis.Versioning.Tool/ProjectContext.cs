// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System.Collections.Generic;
using NuGet.Versioning;

/// <summary>
/// What the evaluation of the projects gave, for a run with <c>--projects</c>.
/// </summary>
/// <param name="IsPrediction">Whether the bump is predicted from the projects, before the build, without packages: the public API is then compiled from them.</param>
/// <param name="BaseVersion">The version of the base, from the name of its tag, or <c>null</c> when it has none.</param>
/// <param name="Removed">The packages that the base packed and that are not packed anymore, which are a major change (MA51).</param>
/// <param name="Declared">The packages whose projects declare a version that is a bump from the version of the base, with the level that it declares, which is a floor of the bump of a prediction.</param>
internal sealed record ProjectContext(bool IsPrediction, NuGetVersion? BaseVersion, IReadOnlyList<RemovedPackage> Removed, IReadOnlyList<(string Id, NuGetVersion BaseVersion, NuGetVersion Version, ChangeLevel Level)> Declared)
{
    /// <summary>
    /// Gets the SDK that the projects were compiled with for a prediction, or <c>null</c> when they were not compiled.
    /// </summary>
    public PredictionSdk? Sdk { get; init; }

    /// <summary>
    /// Gets a value indicating whether the public API of a prediction was compared with the projects at the base, compiled as the projects are, instead of with the packages of the release, see <c>--base sources</c>.
    /// </summary>
    public bool ComparesApiWithSources { get; init; }

    /// <summary>
    /// Gets the highest level that the projects declare, see <see cref="Declared"/>.
    /// </summary>
    public ChangeLevel DeclaredLevel
    {
        get
        {
            var level = ChangeLevel.None;
            foreach (var declared in this.Declared)
            {
                level = declared.Level > level ? declared.Level : level;
            }

            return level;
        }
    }
}
