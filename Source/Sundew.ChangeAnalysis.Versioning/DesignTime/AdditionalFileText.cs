// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AdditionalFileText.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.IO;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// A file that the compiler gives the source generators as an additional file.
/// </summary>
internal sealed class AdditionalFileText : AdditionalText
{
    private readonly Lazy<SourceText?> text;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdditionalFileText"/> class.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    public AdditionalFileText(string path)
    {
        this.Path = path;
        this.text = new Lazy<SourceText?>(() => Read(path));
    }

    /// <inheritdoc/>
    public override string Path { get; }

    /// <inheritdoc/>
    public override SourceText? GetText(CancellationToken cancellationToken = default)
    {
        return this.text.Value;
    }

    private static SourceText? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return SourceText.From(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
