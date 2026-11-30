// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CompilationInputs.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// What the debug information of an assembly records about how the compiler was run, which is enough to compile its sources again without MSBuild:
/// the source files, the text of those that generators added, the options of the compilation and the assemblies it was compiled against.
/// </summary>
/// <param name="Documents">The paths of the source files, in the order the compiler had them.</param>
/// <param name="EmbeddedTexts">The texts that are part of the debug information, by the paths of their source files: what generators added, and every source file of a build that embeds them.</param>
/// <param name="Options">The options of the compilation by their names, such as <c>nullable</c> and <c>language-version</c>, as the compiler writes them. An option that has its default value can be left out.</param>
/// <param name="References">The assemblies and modules that the assembly was compiled against.</param>
public sealed record CompilationInputs(ImmutableArray<string> Documents, ImmutableDictionary<string, string> EmbeddedTexts, ImmutableDictionary<string, string> Options, ImmutableArray<CompiledReference> References)
{
    private const string LanguageVersionOption = "language-version";
    private const string DefineOption = "define";
    private const string NullableOption = "nullable";
    private const string OutputKindOption = "output-kind";
    private const string PlatformOption = "platform";
    private const string OptimizationOption = "optimization";
    private const string CheckedOption = "checked";
    private const string UnsafeOption = "unsafe";
    private const string ReleaseOptimizationPrefix = "release";
    private const char ListSeparator = ',';
    private const byte AssemblyFlag = 1;
    private const byte EmbedInteropTypesFlag = 2;
    private const int ModuleVersionIdSize = 16;

    /// <summary>
    /// Gets the inputs of an assembly whose debug information is not known.
    /// </summary>
    public static CompilationInputs None { get; } = new([], ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty, []);

    /// <summary>
    /// Gets a value indicating whether the debug information recorded the options and the references, which a compiler older than the one of .NET 5 does not.
    /// </summary>
    public bool CanCompile => !this.References.IsDefaultOrEmpty;

    /// <summary>
    /// Reads the inputs of the specified assembly from its debug information: from the file next to it, or from the assembly itself when it is embedded.
    /// </summary>
    /// <param name="assemblyFilePath">The path of the assembly.</param>
    /// <returns>The inputs, which are <see cref="None"/> when it has no debug information.</returns>
    public static CompilationInputs ReadFor(string assemblyFilePath)
    {
        using var symbols = DebugInformation.Symbols.TryOpen(assemblyFilePath);
        return symbols == null ? None : Read(symbols.Reader);
    }

    /// <summary>
    /// Reads the inputs from the specified stream of a portable debug information file.
    /// </summary>
    /// <param name="symbolsStream">The stream.</param>
    /// <returns>The inputs, which are <see cref="None"/> for debug information of the older kind.</returns>
    public static CompilationInputs Read(Stream symbolsStream)
    {
        try
        {
            using var provider = MetadataReaderProvider.FromPortablePdbStream(symbolsStream, MetadataStreamOptions.LeaveOpen);
            return Read(provider.GetMetadataReader());
        }
        catch (BadImageFormatException)
        {
            return None;
        }
    }

    /// <summary>
    /// Reads the inputs from the debug information that is embedded in the specified assembly.
    /// </summary>
    /// <param name="assemblyImage">The content of the assembly.</param>
    /// <returns>The inputs, which are <see cref="None"/> when the assembly has no debug information embedded.</returns>
    public static CompilationInputs ReadEmbedded(ImmutableArray<byte> assemblyImage)
    {
        try
        {
            using var peReader = new PEReader(assemblyImage);
            var embeddedEntry = peReader.ReadDebugDirectory().FirstOrDefault(x => x.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
            if (embeddedEntry.DataSize == 0)
            {
                return None;
            }

            using var provider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(embeddedEntry);
            return Read(provider.GetMetadataReader());
        }
        catch (Exception exception) when (exception is BadImageFormatException or InvalidOperationException)
        {
            return None;
        }
    }

    /// <summary>
    /// Gets the inputs with the paths that the specified source roots give the source files, as <see cref="DebugInformation.Map"/> does.
    /// </summary>
    /// <param name="sourceRoots">The source roots.</param>
    /// <returns>The inputs.</returns>
    public CompilationInputs Map(IEnumerable<SourceRoot> sourceRoots)
    {
        var orderedSourceRoots = SourceRoot.Order(sourceRoots);
        if (orderedSourceRoots.Count == 0)
        {
            return this;
        }

        return this with
        {
            Documents = this.Documents.Select(x => SourceRoot.Map(x, orderedSourceRoots)).ToImmutableArray(),
            EmbeddedTexts = this.EmbeddedTexts.GroupBy(x => SourceRoot.Map(x.Key, orderedSourceRoots), StringComparer.Ordinal).ToImmutableDictionary(x => x.Key, x => x.First().Value, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// Gets the options that the source files were parsed with: the language version and the preprocessor symbols.
    /// </summary>
    /// <returns>The options. The language version is the newest one the compiler knows when the debug information does not have it.</returns>
    public CSharpParseOptions GetParseOptions()
    {
        var languageVersion = this.Options.TryGetValue(LanguageVersionOption, out var version) && LanguageVersionFacts.TryParse(version, out var parsedVersion) ? parsedVersion : LanguageVersion.Preview;
        var symbols = this.Options.TryGetValue(DefineOption, out var define) ? define.Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return CSharpParseOptions.Default.WithLanguageVersion(languageVersion).WithPreprocessorSymbols(symbols);
    }

    /// <summary>
    /// Gets the options of the compilation: what it outputs, the nullable context, and whether unsafe and checked code are the default.
    /// </summary>
    /// <returns>The options.</returns>
    public CSharpCompilationOptions GetCompilationOptions()
    {
        var outputKind = this.Options.TryGetValue(OutputKindOption, out var outputKindText) && Enum.TryParse<OutputKind>(outputKindText, true, out var parsedOutputKind) ? parsedOutputKind : OutputKind.DynamicallyLinkedLibrary;
        var nullable = this.Options.TryGetValue(NullableOption, out var nullableText) && Enum.TryParse<NullableContextOptions>(nullableText, true, out var parsedNullable) ? parsedNullable : NullableContextOptions.Disable;
        var platform = this.Options.TryGetValue(PlatformOption, out var platformText) && Enum.TryParse<Platform>(platformText, true, out var parsedPlatform) ? parsedPlatform : Platform.AnyCpu;
        var optimization = this.Options.TryGetValue(OptimizationOption, out var optimizationText) && optimizationText.StartsWith(ReleaseOptimizationPrefix, StringComparison.OrdinalIgnoreCase) ? OptimizationLevel.Release : OptimizationLevel.Debug;
        return new CSharpCompilationOptions(
            outputKind,
            nullableContextOptions: nullable,
            platform: platform,
            optimizationLevel: optimization,
            checkOverflow: this.IsSet(CheckedOption),
            allowUnsafe: this.IsSet(UnsafeOption),
            metadataImportOptions: MetadataImportOptions.Public);
    }

    private static CompilationInputs Read(MetadataReader reader)
    {
        var documents = ImmutableArray.CreateBuilder<string>(reader.Documents.Count);
        var embeddedTexts = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var documentHandle in reader.Documents)
        {
            var document = reader.GetString(reader.GetDocument(documentHandle).Name);
            documents.Add(document);
            foreach (var handle in reader.GetCustomDebugInformation(documentHandle))
            {
                var customDebugInformation = reader.GetCustomDebugInformation(handle);
                if (reader.GetGuid(customDebugInformation.Kind) == PortablePdbFormat.EmbeddedSourceId && PortablePdbFormat.ReadEmbeddedText(reader.GetBlobBytes(customDebugInformation.Value)) is { } text)
                {
                    embeddedTexts[document] = text;
                }
            }
        }

        var options = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        var references = ImmutableArray.CreateBuilder<CompiledReference>();
        foreach (var handle in reader.GetCustomDebugInformation(EntityHandle.ModuleDefinition))
        {
            var customDebugInformation = reader.GetCustomDebugInformation(handle);
            var kind = reader.GetGuid(customDebugInformation.Kind);
            var blobReader = reader.GetBlobReader(customDebugInformation.Value);
            if (kind == PortablePdbFormat.CompilationOptionsId)
            {
                // The options are pairs of a name and a value, each of which ends with a null character.
                while (blobReader.RemainingBytes > 0)
                {
                    var name = PortablePdbFormat.ReadText(ref blobReader);
                    options[name] = PortablePdbFormat.ReadText(ref blobReader);
                }
            }
            else if (kind == PortablePdbFormat.MetadataReferencesId)
            {
                // Each reference is its file name and its aliases, each ending with a null character, then its kind, the time stamp and size of its image, and the id of its module.
                while (blobReader.RemainingBytes > 0)
                {
                    var fileName = PortablePdbFormat.ReadText(ref blobReader);
                    var aliases = PortablePdbFormat.ReadText(ref blobReader).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries).ToImmutableArray();
                    var flags = blobReader.ReadByte();
                    var timestamp = blobReader.ReadInt32();
                    var imageSize = blobReader.ReadInt32();
                    var moduleVersionId = new Guid(blobReader.ReadBytes(ModuleVersionIdSize));
                    references.Add(new CompiledReference(fileName, aliases, (flags & AssemblyFlag) != 0, (flags & EmbedInteropTypesFlag) != 0, timestamp, imageSize, moduleVersionId));
                }
            }
        }

        return new CompilationInputs(documents.ToImmutable(), embeddedTexts.ToImmutable(), options.ToImmutable(), references.ToImmutable());
    }

    private bool IsSet(string option)
    {
        return this.Options.TryGetValue(option, out var value) && bool.TryParse(value, out var isSet) && isSet;
    }
}
