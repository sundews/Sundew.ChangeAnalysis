// --------------------------------------------------------------------------------------------------------------------
// <copyright file="RemovedDeclaration.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// A declaration that the old version of a source file has and the new one has not.
/// </summary>
/// <param name="Declaration">The declaration as it was.</param>
public sealed record RemovedDeclaration(SourceDeclaration Declaration);
