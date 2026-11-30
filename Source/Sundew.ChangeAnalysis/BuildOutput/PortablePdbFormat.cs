// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PortablePdbFormat.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.IO;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Text;

/// <summary>
/// What the compiler writes into the custom debug information of a portable debug information file, as its documentation describes it.
/// </summary>
internal static class PortablePdbFormat
{
    /// <summary>
    /// The id of the custom debug information in which the compiler records the options it compiled with.
    /// </summary>
    public static readonly Guid CompilationOptionsId = new("B5FEEC05-8CD0-4A83-96DA-466284BB4BD8");

    /// <summary>
    /// The id of the custom debug information in which the compiler records the assemblies it compiled against.
    /// </summary>
    public static readonly Guid MetadataReferencesId = new("7E4D4708-096E-4C5C-AEDA-CB10BA6A740D");

    /// <summary>
    /// The id of the custom debug information that contains the text of a source file.
    /// </summary>
    public static readonly Guid EmbeddedSourceId = new("0E8A571B-6926-466E-B4AD-8AB04611F5FE");

    /// <summary>
    /// Reads a text that ends with a null character, or with the end of the blob.
    /// </summary>
    /// <param name="blobReader">The reader of the blob.</param>
    /// <returns>The text.</returns>
    public static string ReadText(ref BlobReader blobReader)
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

    /// <summary>
    /// Reads the text of an embedded source file, which is preceded by its size, and compressed unless the size is zero.
    /// </summary>
    /// <param name="blob">The blob of the custom debug information.</param>
    /// <returns>The text, or <c>null</c> when the blob is not valid.</returns>
    public static string? ReadEmbeddedText(byte[] blob)
    {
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
}
