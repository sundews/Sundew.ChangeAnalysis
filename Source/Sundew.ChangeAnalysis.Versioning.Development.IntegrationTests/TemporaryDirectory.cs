// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TemporaryDirectory.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.IO;

/// <summary>
/// A directory of its own for a test, which is deleted when the test is done.
/// </summary>
public sealed class TemporaryDirectory : IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TemporaryDirectory"/> class.
    /// </summary>
    public TemporaryDirectory()
    {
        this.Path = Directory.CreateTempSubdirectory("sca-versioning-").FullName;
    }

    /// <summary>
    /// Gets the path of the directory.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Creates a directory below this one.
    /// </summary>
    /// <param name="name">The name of the directory.</param>
    /// <returns>The path of the directory.</returns>
    public string Create(string name)
    {
        return Directory.CreateDirectory(System.IO.Path.Combine(this.Path, name)).FullName;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            Directory.Delete(this.Path, true);
        }
        catch (IOException)
        {
            // A process that still has a file open leaves the directory to the cleanup of the system.
        }
        catch (UnauthorizedAccessException)
        {
            // The same for a file that is still mapped.
        }
    }
}
