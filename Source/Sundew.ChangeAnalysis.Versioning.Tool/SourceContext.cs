// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool;

using System.Collections.Generic;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// What the changes of the sources gave, for a run that compares them.
/// </summary>
/// <param name="Base">What the changes are relative to, such as the tag of the last release, or <c>null</c> when the change source does not say.</param>
/// <param name="FileCount">The number of changed files.</param>
/// <param name="Comparison">The changes of the sources, related to the packages.</param>
/// <param name="Feeds">The NuGet sources that packages were looked for in, one set for each NuGet.Config file that the projects of the packages are restored with.</param>
internal sealed record SourceContext(ChangeBase? Base, int FileCount, SourceComparison Comparison, IReadOnlyList<NuGetFeeds> Feeds);
