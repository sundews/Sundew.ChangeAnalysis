// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// A project as its design-time build gives it.
/// </summary>
/// <param name="ProjectFilePath">The full path of the project file.</param>
/// <param name="ProjectAssetsFile">The full path of the assets file that the restore of the project wrote, or <c>null</c> when the project tells none.</param>
/// <param name="Units">The target frameworks of the project.</param>
public sealed record DesignTimeProject(string ProjectFilePath, string? ProjectAssetsFile, ValueArray<DesignTimeUnit> Units);
