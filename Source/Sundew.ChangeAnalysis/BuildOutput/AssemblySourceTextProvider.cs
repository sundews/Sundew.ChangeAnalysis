// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblySourceTextProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Reads the source files of a code base that was loaded from its assemblies: from the file system, and what has no file from the debug information.
/// The compiler puts the text of what a source generator added into the debug information, so that code can be looked at as well.
/// <c>AssemblyCodeBaseLoader</c> gives the code base it loads such a provider. It is for a code base whose assemblies are indexed one by one, with <c>AssemblyIndexer</c>.
/// </summary>
public sealed class AssemblySourceTextProvider : ISourceTextProvider
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IReadOnlyDictionary<string, (string AssemblyFilePath, string Document)> embeddedDocuments;

    private AssemblySourceTextProvider(IReadOnlyDictionary<string, (string AssemblyFilePath, string Document)> embeddedDocuments)
    {
        this.embeddedDocuments = embeddedDocuments;
    }

    /// <summary>
    /// Creates the provider for the source files of the specified assemblies.
    /// </summary>
    /// <param name="assemblyFilePaths">The paths of the assemblies. The debug information of each is expected next to it or in it.</param>
    /// <param name="sourceRoots">The directories that the build wrote other paths for in the debug information.</param>
    /// <returns>The provider.</returns>
    public static AssemblySourceTextProvider Create(IEnumerable<string> assemblyFilePaths, IEnumerable<SourceRoot>? sourceRoots = null)
    {
        var orderedSourceRoots = SourceRoot.Order(sourceRoots ?? []);
        var embeddedDocuments = new Dictionary<string, (string AssemblyFilePath, string Document)>(PathComparer);
        foreach (var assemblyFilePath in assemblyFilePaths)
        {
            var fullPath = Path.GetFullPath(assemblyFilePath);
            Add(embeddedDocuments, fullPath, DebugInformation.ReadFor(fullPath).Map(orderedSourceRoots));
        }

        return new AssemblySourceTextProvider(embeddedDocuments);
    }

    /// <summary>
    /// Gets the text of the specified source file.
    /// </summary>
    /// <param name="filePath">The full path of the file.</param>
    /// <returns>The text of the file, or the text that the debug information of an assembly has for it, or <c>null</c> when neither is there.</returns>
    public string? GetText(string filePath)
    {
        return FileSourceTextProvider.Instance.GetText(filePath)
               ?? (this.embeddedDocuments.TryGetValue(filePath, out var embeddedDocument) ? DebugInformation.ReadEmbeddedText(embeddedDocument.AssemblyFilePath, embeddedDocument.Document) : null);
    }

    /// <summary>
    /// Creates the provider for the source files of assemblies whose debug information was read already.
    /// </summary>
    /// <param name="assemblies">The full paths of the assemblies and their debug information, with the paths of the source files as they are on disk.</param>
    /// <returns>The provider.</returns>
    internal static AssemblySourceTextProvider Create(IEnumerable<(string AssemblyFilePath, DebugInformation DebugInformation)> assemblies)
    {
        var embeddedDocuments = new Dictionary<string, (string AssemblyFilePath, string Document)>(PathComparer);
        foreach (var (assemblyFilePath, debugInformation) in assemblies)
        {
            Add(embeddedDocuments, assemblyFilePath, debugInformation);
        }

        return new AssemblySourceTextProvider(embeddedDocuments);
    }

    private static void Add(Dictionary<string, (string AssemblyFilePath, string Document)> embeddedDocuments, string assemblyFilePath, DebugInformation debugInformation)
    {
        foreach (var (path, document) in debugInformation.EmbeddedDocuments)
        {
            if (Path.IsPathRooted(path))
            {
                embeddedDocuments.TryAdd(Path.GetFullPath(path), (assemblyFilePath, document));
            }
        }
    }
}
