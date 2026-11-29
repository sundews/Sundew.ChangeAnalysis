// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeSourceArgument.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.ToolHost;

/// <summary>
/// What <c>--since</c> gives: the scheme of a change source, a <c>#</c> and what the change source is given, or a value on its own for the default change source.
/// </summary>
internal static class ChangeSourceArgument
{
    /// <summary>
    /// The separator of a scheme and its value.
    /// </summary>
    public const char SchemeSeparator = '#';

    /// <summary>
    /// Splits the value of <c>--since</c> into the scheme of its change source and what the change source is given.
    /// </summary>
    /// <param name="since">The value of <c>--since</c>.</param>
    /// <param name="defaultScheme">The scheme of the change source that a value on its own is for.</param>
    /// <returns>The scheme and the value.</returns>
    public static (string Scheme, string Value) Split(string since, string defaultScheme)
    {
        // A value of the default change source that contains a # needs the scheme: git#feature#1.
        var separatorIndex = since.IndexOf(SchemeSeparator);
        return separatorIndex < 0 ? (defaultScheme, since) : (since[..separatorIndex], since[(separatorIndex + 1)..]);
    }
}
