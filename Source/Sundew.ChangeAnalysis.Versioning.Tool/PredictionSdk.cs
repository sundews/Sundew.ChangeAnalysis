// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PredictionSdk.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

/// <summary>
/// The SDK whose MSBuild gave the compiler arguments of a prediction.
/// </summary>
/// <param name="Version">The version of the SDK.</param>
/// <param name="MSBuildVersion">The version of its MSBuild.</param>
/// <param name="CompilerVersion">The version of its compiler, or <c>null</c> when it is not known.</param>
internal sealed record PredictionSdk(string Version, string MSBuildVersion, string? CompilerVersion);
