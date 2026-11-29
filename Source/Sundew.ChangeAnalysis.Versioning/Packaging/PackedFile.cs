// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackedFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// A file of a package other than its manifest and the assemblies that code compiles against: a README, documentation, content, a tool or an analyzer.
/// </summary>
/// <param name="Path">The path of the file in the package.</param>
/// <param name="Hash">The SHA-256 hash of the content of the file, in hexadecimal.</param>
public sealed record PackedFile(string Path, string Hash);
