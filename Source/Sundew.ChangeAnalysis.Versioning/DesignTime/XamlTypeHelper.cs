// --------------------------------------------------------------------------------------------------------------------
// <copyright file="XamlTypeHelper.cs" company="Sundews">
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
/// The public class XamlGeneratedNamespace.GeneratedInternalTypeHelper, which the markup compiler of WPF generates for XAML that uses internal types or members of its own project.
/// A design-time build generates it whenever the XAML uses types of its own project, and a build only when they or their members are internal, which only the second pass of the markup compiler tells,
/// after a temporary assembly was compiled. Otherwise a build compiles its file empty. So a prediction cannot tell whether a build has it, and takes it from the release.
/// </summary>
public static class XamlTypeHelper
{
    /// <summary>
    /// The name of the file that the markup compiler generates it in.
    /// </summary>
    public const string FileName = "GeneratedInternalTypeHelper.g.cs";

    private const string Namespace = "XamlGeneratedNamespace";
    private const string Name = "GeneratedInternalTypeHelper";

    /// <summary>
    /// Tells whether an assembly has the type helper.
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
            return metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Any(x => metadata.StringComparer.Equals(x.Name, Name) && metadata.StringComparer.Equals(x.Namespace, Namespace));
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
