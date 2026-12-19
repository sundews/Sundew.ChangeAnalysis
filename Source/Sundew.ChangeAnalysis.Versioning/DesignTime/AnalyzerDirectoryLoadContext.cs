// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AnalyzerDirectoryLoadContext.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// Loads the analyzers of a directory and the assemblies next to them, as the compiler does: the assemblies of the compiler and of the framework are those of the process.
/// </summary>
internal sealed class AnalyzerDirectoryLoadContext : AssemblyLoadContext
{
    private readonly string directory;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnalyzerDirectoryLoadContext"/> class.
    /// </summary>
    /// <param name="directory">The directory of the analyzers.</param>
    public AnalyzerDirectoryLoadContext(string directory)
        : base($"Sundew.ChangeAnalysis.Versioning analyzers {directory}")
    {
        this.directory = directory;
    }

    /// <summary>
    /// Gets a value indicating whether an assembly is one of the compiler or the framework, which the process has, and which analyzers share with it.
    /// </summary>
    /// <param name="name">The simple name of the assembly.</param>
    /// <returns><c>true</c> when it is.</returns>
    public static bool IsShared(string name)
    {
        return name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
            || name.StartsWith("System.", StringComparison.Ordinal)
            || name is "System" or "netstandard" or "mscorlib";
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name || IsShared(name))
        {
            return null;
        }

        var path = Path.Combine(this.directory, name + ".dll");
        return File.Exists(path) ? this.LoadFromAssemblyPath(path) : null;
    }
}
