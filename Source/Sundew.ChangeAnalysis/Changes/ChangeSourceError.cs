// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSourceError.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Changes;

/// <summary>
/// The reason an <see cref="IChangeSource"/> could not get its changes.
/// A change source derives its own errors from this record, so that they can be told apart.
/// </summary>
/// <param name="Message">The message that describes the error.</param>
public abstract record ChangeSourceError(string Message);
