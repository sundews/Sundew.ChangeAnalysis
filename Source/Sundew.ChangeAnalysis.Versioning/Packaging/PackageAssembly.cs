// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageAssembly.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System.Collections.Immutable;

/// <summary>
/// An assembly that code compiles against when it references the package.
/// </summary>
/// <param name="Path">The path of the assembly in the package, such as <c>lib/net10.0/Sundew.Base.dll</c>.</param>
/// <param name="Image">The content of the assembly.</param>
public sealed record PackageAssembly(string Path, ImmutableArray<byte> Image)
{
    /// <summary>
    /// Gets the name of the file of the assembly, which is how the assemblies of two versions of a package are paired.
    /// </summary>
    public string FileName => System.IO.Path.GetFileName(this.Path);

    /// <summary>
    /// Gets the name of the assembly, as other assemblies reference it.
    /// </summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(this.Path);
}
