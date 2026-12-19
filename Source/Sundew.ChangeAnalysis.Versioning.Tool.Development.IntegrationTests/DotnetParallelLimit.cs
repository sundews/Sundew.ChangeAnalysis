// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DotnetParallelLimit.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using TUnit.Core.Interfaces;

/// <summary>
/// How many tests that restore, pack and predict with MSBuild run at the same time: each starts MSBuild more than once, and too many at once make them slow enough to time out.
/// </summary>
public sealed class DotnetParallelLimit : IParallelLimit
{
    /// <inheritdoc/>
    public int Limit => 4;
}
