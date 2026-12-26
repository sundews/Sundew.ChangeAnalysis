// --------------------------------------------------------------------------------------------------------------------
// <copyright file="WindowsAppSdkXaml.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

/// <summary>
/// What the XAML compiler of the Windows App SDK adds to an assembly: a public provider of the metadata of its XAML, and public members and interfaces of the classes that the XAML defines.
/// It generates them from the assembly that it compiled the sources into first, so the arguments of the compiler in a design-time build do not have them, and a prediction cannot tell them.
/// </summary>
public static class WindowsAppSdkXaml
{
    private const string NamespaceEnd = "_XamlTypeInfo";
    private const string Name = "XamlMetaDataProvider";

    /// <summary>
    /// Tells whether an assembly has what the XAML compiler adds, which it has with any XAML.
    /// </summary>
    /// <param name="image">The assembly.</param>
    /// <returns><c>true</c> when it has it, and <c>false</c> when it does not or cannot be read.</returns>
    public static bool IsIn(ImmutableArray<byte> image)
    {
        try
        {
            using var reader = new PEReader(image);
            if (!reader.HasMetadata)
            {
                return false;
            }

            var metadata = reader.GetMetadataReader();
            return metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Any(x => metadata.StringComparer.Equals(x.Name, Name) && metadata.GetString(x.Namespace).EndsWith(NamespaceEnd, StringComparison.Ordinal));
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
