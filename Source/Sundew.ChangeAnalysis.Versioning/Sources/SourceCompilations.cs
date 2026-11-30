// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceCompilations.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using Microsoft.CodeAnalysis.CSharp;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// The compilations of the sources of an assembly as they were at the base and as they are now, with the same options and the same references.
/// </summary>
/// <param name="Base">The compilation of the sources at the base: each changed file has the text it had, a file that was added is left out, and one that was deleted is there.</param>
/// <param name="Current">The compilation of the sources as the assembly was built from them.</param>
/// <param name="Notes">What the compilations could not have as the build had it, such as an assembly that was compiled against and is not found.</param>
public sealed record SourceCompilations(CSharpCompilation Base, CSharpCompilation Current, ValueArray<string> Notes);
