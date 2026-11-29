// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeLevel.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The level of a change: the part of a version that the change requires to be raised.
/// The levels are ordered, so the level of a set of changes is the highest level among them.
/// </summary>
public enum ChangeLevel
{
    /// <summary>
    /// Nothing that ships differs, so no new version is needed.
    /// </summary>
    None,

    /// <summary>
    /// What ships differs and its contract does not.
    /// </summary>
    Patch,

    /// <summary>
    /// No consumer breaks, but the contract is larger or more permissive: code written against the new version may not work with the old one.
    /// </summary>
    Minor,

    /// <summary>
    /// A consumer can break: it fails at run time without being recompiled, it no longer compiles, it compiles with a new warning, or it means something else after it is recompiled.
    /// </summary>
    Major,
}
