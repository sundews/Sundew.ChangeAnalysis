// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AttributeComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

/// <summary>
/// Compares the attributes of a symbol of the public API to the attributes of the same symbol of the base.
/// </summary>
internal static class AttributeComparer
{
    public static void Compare(ComparisonContext context, ISymbol baseSymbol, ISymbol symbol)
    {
        var baseData = baseSymbol.GetAttributes();
        var data = symbol.GetAttributes();
        ComparePlatforms(context, baseSymbol, symbol, baseData, data);
        if (baseSymbol is INamedTypeSymbol baseType && symbol is INamedTypeSymbol type)
        {
            CompareAttributeUsage(context, baseType, type);
        }

        Compare(context, baseSymbol, symbol, baseData, data, false);
    }

    public static void CompareReturnValue(ComparisonContext context, IMethodSymbol baseMethod, IMethodSymbol method)
    {
        Compare(context, baseMethod, method, baseMethod.GetReturnTypeAttributes(), method.GetReturnTypeAttributes(), true);
    }

    private static void Compare(ComparisonContext context, ISymbol baseSymbol, ISymbol symbol, ImmutableArray<AttributeData> baseData, ImmutableArray<AttributeData> data, bool isOnReturnValue)
    {
        var baseAttributes = ApiAttributes.GetAttributes(baseData);
        var attributes = ApiAttributes.GetAttributes(data);
        foreach (var name in baseAttributes.Select(x => x.Name).Concat(attributes.Select(x => x.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (ApiAttributes.IsComparedSeparately(name))
            {
                continue;
            }

            var baseOfName = baseAttributes.Where(x => x.Name == name).ToList();
            var ofName = attributes.Where(x => x.Name == name).ToList();
            if (baseOfName.Count == 1 && ofName.Count == 1)
            {
                if (baseOfName[0].Text != ofName[0].Text)
                {
                    context.Add(ApiDifference._AttributeChanged(symbol, baseOfName[0].Data, ofName[0].Data, ApiAttributes.GetKind(baseOfName[0]), ApiAttributes.GetKind(ofName[0]), isOnReturnValue), baseSymbol);
                }

                continue;
            }

            // An attribute that can be there more than once is removed when the base has it once more than the symbol, and added the other way around.
            foreach (var baseAttribute in baseOfName)
            {
                var index = ofName.FindIndex(x => x.Text == baseAttribute.Text);
                if (index >= 0)
                {
                    ofName.RemoveAt(index);
                }
                else
                {
                    context.Add(ApiDifference._AttributeRemoved(symbol, baseAttribute.Data, ApiAttributes.GetKind(baseAttribute), isOnReturnValue), baseSymbol);
                }
            }

            foreach (var attribute in ofName)
            {
                context.Add(ApiDifference._AttributeAdded(symbol, attribute.Data, ApiAttributes.GetKind(attribute), isOnReturnValue), baseSymbol);
            }
        }
    }

    private static void ComparePlatforms(ComparisonContext context, ISymbol baseSymbol, ISymbol symbol, ImmutableArray<AttributeData> baseData, ImmutableArray<AttributeData> data)
    {
        // Without a supported platform everything is supported, so the first one that is named narrows it down.
        var baseSupported = ApiAttributes.GetPlatforms(baseData, ApiAttributes.SupportedOSPlatformAttribute);
        var supported = ApiAttributes.GetPlatforms(data, ApiAttributes.SupportedOSPlatformAttribute);
        var baseUnsupported = ApiAttributes.GetPlatforms(baseData, ApiAttributes.UnsupportedOSPlatformAttribute);
        var unsupported = ApiAttributes.GetPlatforms(data, ApiAttributes.UnsupportedOSPlatformAttribute);
        if (baseSupported.SetEquals(supported) && baseUnsupported.SetEquals(unsupported))
        {
            return;
        }

        var isNarrowed = (baseSupported.Count == 0 && supported.Count > 0)
            || (baseSupported.Count > 0 && supported.Count > 0 && !baseSupported.IsSubsetOf(supported))
            || !unsupported.IsSubsetOf(baseUnsupported);
        context.Add(ApiDifference._PlatformSupportChanged(baseSymbol, symbol, isNarrowed), baseSymbol);
    }

    private static void CompareAttributeUsage(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type)
    {
        var baseUsage = ApiAttributes.GetAttributeUsage(baseType);
        var usage = ApiAttributes.GetAttributeUsage(type);
        if (baseUsage == null || usage == null || baseUsage == usage)
        {
            return;
        }

        var (baseValidOn, baseAllowMultiple, _) = baseUsage.Value;
        var (validOn, allowMultiple, _) = usage.Value;
        var change = (baseValidOn & ~validOn) != 0 || (baseAllowMultiple && !allowMultiple)
            ? AttributeUsageChange.Narrowed
            : baseValidOn != validOn || baseAllowMultiple != allowMultiple ? AttributeUsageChange.Widened : AttributeUsageChange.Other;
        context.Add(ApiDifference._AttributeUsageChanged(baseType, type, change), baseType);
    }
}
