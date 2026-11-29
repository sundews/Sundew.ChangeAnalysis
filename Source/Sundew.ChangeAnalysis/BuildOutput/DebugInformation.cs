// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DebugInformation.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// What the debug information of an assembly tells about how it was compiled: the source files it was compiled from,
/// and the language version and the preprocessor symbols they were parsed with.
/// </summary>
/// <param name="Documents">The paths of the source files.</param>
/// <param name="EmbeddedDocuments">The source files whose text is part of the debug information: the path that each of them has in it, by the path of the source file.
/// The compiler embeds what a source generator added, which has no file of its own.</param>
/// <param name="LanguageVersion">The C# language version, if the debug information has it.</param>
/// <param name="PreprocessorSymbols">The preprocessor symbols.</param>
public sealed record DebugInformation(ImmutableArray<string> Documents, ImmutableDictionary<string, string> EmbeddedDocuments, string? LanguageVersion, ImmutableArray<string> PreprocessorSymbols)
{
    private const string SymbolsFileExtension = ".pdb";
    private const string LanguageVersionOption = "language-version";
    private const string DefineOption = "define";
    private const char DefineSeparator = ',';

    // The id of the custom debug information in which the compiler records the options it compiled with.
    private static readonly Guid CompilationOptionsId = new("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8");

    // The id of the custom debug information that contains the text of a source file.
    private static readonly Guid EmbeddedSourceId = new("0E8A571B-6926-466E-B4AD-8AB04611F5FE");

    /// <summary>
    /// Gets the debug information of an assembly that has none.
    /// </summary>
    public static DebugInformation None { get; } = new(ImmutableArray<string>.Empty, ImmutableDictionary<string, string>.Empty, null, ImmutableArray<string>.Empty);

    /// <summary>
    /// Reads the debug information of the specified assembly: from the file next to it, or from the assembly itself when it is embedded.
    /// </summary>
    /// <param name="assemblyFilePath">The path of the assembly.</param>
    /// <returns>The debug information, which is <see cref="None"/> when there is none.</returns>
    public static DebugInformation ReadFor(string assemblyFilePath)
    {
        using var symbols = Symbols.TryOpen(assemblyFilePath);
        return symbols == null ? None : Read(symbols.Reader);
    }

    /// <summary>
    /// Reads the debug information that is embedded in the specified assembly, as a build with <c>DebugType</c> <c>embedded</c> puts it there.
    /// </summary>
    /// <param name="assemblyImage">The content of the assembly.</param>
    /// <returns>The debug information, which is <see cref="None"/> when the assembly has none embedded.</returns>
    public static DebugInformation ReadEmbedded(ImmutableArray<byte> assemblyImage)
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
            // A file that is no assembly tells nothing that is of use here.
            return None;
        }
    }

    /// <summary>
    /// Reads the debug information from the specified stream of a portable debug information file.
    /// </summary>
    /// <param name="symbolsStream">The stream.</param>
    /// <returns>The debug information.</returns>
    public static DebugInformation Read(Stream symbolsStream)
    {
        try
        {
            using var provider = MetadataReaderProvider.FromPortablePdbStream(symbolsStream, MetadataStreamOptions.LeaveOpen);
            return Read(provider.GetMetadataReader());
        }
        catch (BadImageFormatException)
        {
            // Debug information of the older kind tells nothing that is of use here.
            return None;
        }
    }

    /// <summary>
    /// Reads the text of a source file that is part of the debug information of the specified assembly.
    /// </summary>
    /// <param name="assemblyFilePath">The path of the assembly.</param>
    /// <param name="document">The path that the source file has in the debug information.</param>
    /// <returns>The text, or <c>null</c> when the debug information does not contain it.</returns>
    public static string? ReadEmbeddedText(string assemblyFilePath, string document)
    {
        using var symbols = Symbols.TryOpen(assemblyFilePath);
        if (symbols == null)
        {
            return null;
        }

        var reader = symbols.Reader;
        foreach (var documentHandle in reader.Documents)
        {
            if (reader.GetString(reader.GetDocument(documentHandle).Name) != document)
            {
                continue;
            }

            foreach (var handle in reader.GetCustomDebugInformation(documentHandle))
            {
                var customDebugInformation = reader.GetCustomDebugInformation(handle);
                if (reader.GetGuid(customDebugInformation.Kind) == EmbeddedSourceId)
                {
                    return ReadEmbeddedText(reader.GetBlobBytes(customDebugInformation.Value));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the debug information with the paths that the specified source roots give its source files.
    /// </summary>
    /// <param name="sourceRoots">The source roots. A path is given the directory of the root with the longest mapped path that it starts with.</param>
    /// <returns>The debug information. The embedded source files are by the paths they get, and say what path they have in the debug information.</returns>
    public DebugInformation Map(IEnumerable<SourceRoot> sourceRoots)
    {
        var orderedSourceRoots = SourceRoot.Order(sourceRoots);
        if (orderedSourceRoots.Count == 0)
        {
            return this;
        }

        return this with
        {
            Documents = this.Documents.Select(x => SourceRoot.Map(x, orderedSourceRoots)).ToImmutableArray(),
            EmbeddedDocuments = this.EmbeddedDocuments.GroupBy(x => SourceRoot.Map(x.Key, orderedSourceRoots), StringComparer.Ordinal).ToImmutableDictionary(x => x.Key, x => x.First().Value, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// Gets the options that the source files were parsed with: the language version and the preprocessor symbols, which decide what code the directives of a file disable.
    /// </summary>
    /// <returns>The options. The language version is the newest one the compiler knows when the debug information does not have it.</returns>
    public CSharpParseOptions GetParseOptions()
    {
        // The compiler takes a missing version for the default one, and the newest one parses what any of them do.
        var languageVersion = !string.IsNullOrWhiteSpace(this.LanguageVersion) && LanguageVersionFacts.TryParse(this.LanguageVersion, out var parsedLanguageVersion)
            ? parsedLanguageVersion
            : Microsoft.CodeAnalysis.CSharp.LanguageVersion.Preview;
        return CSharpParseOptions.Default.WithLanguageVersion(languageVersion).WithPreprocessorSymbols(this.PreprocessorSymbols);
    }

    private static DebugInformation Read(MetadataReader reader)
    {
        var documents = ImmutableArray.CreateBuilder<string>(reader.Documents.Count);
        var embeddedDocuments = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var documentHandle in reader.Documents)
        {
            var document = reader.GetString(reader.GetDocument(documentHandle).Name);
            documents.Add(document);
            foreach (var handle in reader.GetCustomDebugInformation(documentHandle))
            {
                if (reader.GetGuid(reader.GetCustomDebugInformation(handle).Kind) == EmbeddedSourceId)
                {
                    embeddedDocuments[document] = document;
                }
            }
        }

        string? languageVersion = null;
        var preprocessorSymbols = ImmutableArray<string>.Empty;
        foreach (var handle in reader.GetCustomDebugInformation(EntityHandle.ModuleDefinition))
        {
            var customDebugInformation = reader.GetCustomDebugInformation(handle);
            if (reader.GetGuid(customDebugInformation.Kind) != CompilationOptionsId)
            {
                continue;
            }

            // The options are pairs of a name and a value, each of which ends with a null character.
            var blobReader = reader.GetBlobReader(customDebugInformation.Value);
            while (blobReader.RemainingBytes > 0)
            {
                var name = ReadText(ref blobReader);
                var value = ReadText(ref blobReader);
                switch (name)
                {
                    case LanguageVersionOption:
                        languageVersion = value;
                        break;
                    case DefineOption:
                        preprocessorSymbols = value.Split(DefineSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToImmutableArray();
                        break;
                }
            }
        }

        return new DebugInformation(documents.ToImmutable(), embeddedDocuments.ToImmutable(), languageVersion, preprocessorSymbols);
    }

    private static string ReadText(ref BlobReader blobReader)
    {
        var length = blobReader.IndexOf(0);
        if (length < 0)
        {
            return blobReader.ReadUTF8(blobReader.RemainingBytes);
        }

        var text = blobReader.ReadUTF8(length);
        blobReader.ReadByte();
        return text;
    }

    private static string? ReadEmbeddedText(byte[] blob)
    {
        // The text is preceded by its size, which is zero when the text is not compressed.
        if (blob.Length < sizeof(int))
        {
            return null;
        }

        try
        {
            using var content = new MemoryStream(blob, sizeof(int), blob.Length - sizeof(int));
            using Stream stream = BitConverter.ToInt32(blob, 0) == 0 ? content : new DeflateStream(content, CompressionMode.Decompress);
            using var textReader = new StreamReader(stream, Encoding.UTF8, true);
            return textReader.ReadToEnd();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private sealed class Symbols : IDisposable
    {
        private readonly Stream stream;
        private readonly PEReader? peReader;
        private readonly MetadataReaderProvider provider;

        private Symbols(Stream stream, PEReader? peReader, MetadataReaderProvider provider, MetadataReader reader)
        {
            this.stream = stream;
            this.peReader = peReader;
            this.provider = provider;
            this.Reader = reader;
        }

        public MetadataReader Reader { get; }

        public static Symbols? TryOpen(string assemblyFilePath)
        {
            Stream? stream = null;
            PEReader? peReader = null;
            MetadataReaderProvider? provider = null;
            try
            {
                var symbolsFilePath = Path.ChangeExtension(assemblyFilePath, SymbolsFileExtension);
                if (File.Exists(symbolsFilePath))
                {
                    stream = File.OpenRead(symbolsFilePath);
                    provider = MetadataReaderProvider.FromPortablePdbStream(stream, MetadataStreamOptions.LeaveOpen);
                    return new Symbols(stream, null, provider, provider.GetMetadataReader());
                }

                stream = File.OpenRead(assemblyFilePath);
                peReader = new PEReader(stream, PEStreamOptions.LeaveOpen);
                var embeddedEntry = peReader.ReadDebugDirectory().FirstOrDefault(x => x.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
                if (embeddedEntry.DataSize != 0)
                {
                    provider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(embeddedEntry);
                    return new Symbols(stream, peReader, provider, provider.GetMetadataReader());
                }
            }
            catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A file that is no assembly, or debug information of the older kind, tells nothing that is of use here.
            }

            provider?.Dispose();
            peReader?.Dispose();
            stream?.Dispose();
            return null;
        }

        public void Dispose()
        {
            this.provider.Dispose();
            this.peReader?.Dispose();
            this.stream.Dispose();
        }
    }
}
