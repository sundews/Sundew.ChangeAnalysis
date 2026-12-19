// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SdkInfo.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.BuildHost;

using System;

/// <summary>
/// The .NET SDK that a directory chooses.
/// </summary>
/// <param name="Dotnet">The dotnet executable.</param>
/// <param name="Directory">The directory of the SDK.</param>
/// <param name="Version">The version of the SDK.</param>
/// <param name="RuntimeMajor">The major version of the runtime that its MSBuild runs on.</param>
/// <param name="CompilerVersion">The assembly version of its compiler, or <c>null</c> when it is not known.</param>
/// <param name="CompilerProductVersion">The product version of its compiler, or <c>null</c> when it is not known.</param>
internal sealed record SdkInfo(string Dotnet, string Directory, string Version, int RuntimeMajor, Version? CompilerVersion, string? CompilerProductVersion);
