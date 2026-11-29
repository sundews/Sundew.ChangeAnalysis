// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImplicitEnumValue.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

using System.Globalization;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Where a member of an enum that is declared without a value has its value from: it counts on from the last member before it that is declared with a value,
/// and from zero when there is no such member.
/// So such a member gets another value without a change of its own: when a member is added or removed before it, when the members are put in another order,
/// and when the value it counts on from is another one.
/// </summary>
/// <param name="Source">The last member before the member that is declared with a value, or <c>null</c> when there is none.</param>
/// <param name="Offset">The number of members from that member to the member, or from the first member of the enum when there is none.</param>
public readonly record struct ImplicitEnumValue(EnumMemberDeclarationSyntax? Source, int Offset)
{
    /// <summary>
    /// Adds what the value is computed from to the hash of the tokens of the member, so that the member has changed when its value is computed from something else.
    /// The member that is counted on from is added by the tokens of its value and not by its name: another name does not give it another value.
    /// </summary>
    /// <param name="hash">The hash of the tokens of the member.</param>
    /// <returns>The hash that includes what the value of the member is computed from.</returns>
    internal ulong AddTo(ulong hash)
    {
        hash = TokenHash.Add(hash, this.Offset.ToString(CultureInfo.InvariantCulture));
        if (this.Source?.EqualsValue is { } equalsValue)
        {
            foreach (var token in equalsValue.Value.DescendantTokens())
            {
                hash = TokenHash.Add(hash, token.Text);
            }
        }

        return hash;
    }
}
