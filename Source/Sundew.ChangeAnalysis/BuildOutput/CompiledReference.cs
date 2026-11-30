// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CompiledReference.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Immutable;

/// <summary>
/// An assembly or a module that an assembly was compiled against, as its debug information records it: by its file name and the id of its module,
/// which tells it apart from every other build of a file of the same name.
/// </summary>
/// <param name="FileName">The name of the file, such as <c>System.Runtime.dll</c>.</param>
/// <param name="Aliases">The extern aliases that the reference was given.</param>
/// <param name="IsAssembly">A value indicating whether it is an assembly, and not a module.</param>
/// <param name="EmbedsInteropTypes">A value indicating whether the interop types that it has are embedded.</param>
/// <param name="Timestamp">The time stamp of its header.</param>
/// <param name="ImageSize">The size of its image.</param>
/// <param name="ModuleVersionId">The id of its module.</param>
public sealed record CompiledReference(string FileName, ImmutableArray<string> Aliases, bool IsAssembly, bool EmbedsInteropTypes, int Timestamp, int ImageSize, Guid ModuleVersionId);
