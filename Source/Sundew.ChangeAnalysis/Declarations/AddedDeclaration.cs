// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AddedDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A declaration that the new version of a source file has and the old one has not.
/// </summary>
/// <param name="Declaration">The declaration.</param>
public sealed record AddedDeclaration(SourceDeclaration Declaration);
