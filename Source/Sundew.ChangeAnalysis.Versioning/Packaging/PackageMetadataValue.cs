// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageMetadataValue.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// An element of the metadata of a package, such as its description or its license.
/// </summary>
/// <param name="Name">The name of the element in the manifest.</param>
/// <param name="Value">The text of the element, with its attributes and the elements it contains.</param>
public sealed record PackageMetadataValue(string Name, string Value);
