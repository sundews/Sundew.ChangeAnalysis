// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Breaks.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;

/// <summary>
/// The ways a change can break a consumer of the last release.
/// </summary>
[Flags]
public enum Breaks
{
    /// <summary>
    /// The change breaks no consumer.
    /// </summary>
    None = 0,

    /// <summary>
    /// A consumer that is not recompiled fails at run time.
    /// </summary>
    Binary = 1,

    /// <summary>
    /// A consumer no longer compiles.
    /// </summary>
    Source = 2,

    /// <summary>
    /// A consumer compiles with a warning in code that was clean, which stops a build that treats warnings as errors.
    /// </summary>
    Warning = 4,

    /// <summary>
    /// A consumer compiles and means something else.
    /// </summary>
    Behavior = 8,
}
