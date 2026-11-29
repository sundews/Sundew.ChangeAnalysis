// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiAttribute.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using Microsoft.CodeAnalysis;

/// <summary>
/// An attribute of the public API in the form it is compared in.
/// </summary>
/// <param name="Name">The full name of the attribute class.</param>
/// <param name="Text">The attribute with its arguments, written the same way for an attribute of sources and one of an assembly.</param>
/// <param name="Data">The attribute.</param>
internal readonly record struct ApiAttribute(string Name, string Text, AttributeData Data);
