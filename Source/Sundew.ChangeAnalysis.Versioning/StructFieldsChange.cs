// --------------------------------------------------------------------------------------------------------------------
// <copyright file="StructFieldsChange.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The changes of the fields of a struct that break code that uses the struct, without a field of the public API being changed.
/// </summary>
public enum StructFieldsChange
{
    /// <summary>
    /// The struct got its first instance field that is not public, so code that assigned all of its fields can no longer use it without calling a constructor.
    /// </summary>
    FirstNonPublicField,

    /// <summary>
    /// The struct got a field that makes it a managed type, so it can no longer be used where an unmanaged type is required.
    /// </summary>
    BecameManaged,
}
