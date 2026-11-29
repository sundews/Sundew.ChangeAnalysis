// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageDependencyGroup.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The dependencies of a package for code that targets a framework.
/// </summary>
/// <param name="Framework">The framework, which is <see cref="NuGetFramework.AnyFramework"/> for the dependencies of every framework.</param>
/// <param name="Dependencies">The dependencies, which include the shared frameworks that the package needs.</param>
public sealed record PackageDependencyGroup(NuGetFramework Framework, ValueArray<PackageDependency> Dependencies);
