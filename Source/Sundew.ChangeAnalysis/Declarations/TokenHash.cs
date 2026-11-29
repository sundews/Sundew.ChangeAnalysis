// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TokenHash.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// Hashes the tokens of a declaration, so that an index can tell whether a declaration changed without keeping its text.
/// The hash is the same in every process and on every platform, so that it never depends on where a declaration is hashed.
/// </summary>
internal static class TokenHash
{
    /// <summary>
    /// The hash of no tokens.
    /// </summary>
    public const ulong Seed = 14695981039346656037UL;

    private const ulong Prime = 1099511628211UL;
    private const ulong TokenSeparator = 0xFFFF;
    private const char CarriageReturn = '\r';

    /// <summary>
    /// Adds the text of a token to the specified hash.
    /// </summary>
    /// <param name="hash">The hash of the tokens so far.</param>
    /// <param name="tokenText">The text of the token.</param>
    /// <returns>The hash that includes the token.</returns>
    public static ulong Add(ulong hash, string tokenText)
    {
        // FNV-1a over the characters. The separator keeps two tokens apart from one token that consists of both of their texts.
        // A token can contain line endings, as a string that spans lines does. Whether a file has them as one character or as two depends on how it was checked out,
        // and the text that source control keeps of it may have the other kind, so the two kinds are the same here.
        unchecked
        {
            foreach (var character in tokenText)
            {
                if (character == CarriageReturn)
                {
                    continue;
                }

                hash = (hash ^ character) * Prime;
            }

            return (hash ^ TokenSeparator) * Prime;
        }
    }
}
