// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Microsoft.CodeAnalysis;

/// <summary>
/// A project of a code base: the compilation of its sources as they are now.
/// A project that is built for several target frameworks is a project for each of them.
/// </summary>
/// <param name="Name">The name of the project.</param>
/// <param name="FilePath">The path of the project file, if there is one. A change of that file impacts the project as a whole.</param>
/// <param name="Compilation">The compilation of the project. The paths of its syntax trees are what the paths of changed files are matched to.</param>
public sealed record CodeProject(string Name, string? FilePath, Compilation Compilation);
