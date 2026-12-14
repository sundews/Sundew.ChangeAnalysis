// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitChangeSourceOptions.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using Sundew.Base.Collections.Immutable;

/// <summary>
/// The options of a <see cref="GitChangeSource"/>.
/// </summary>
public sealed record GitChangeSourceOptions
{
    /// <summary>
    /// Gets the default options.
    /// </summary>
    public static GitChangeSourceOptions Default { get; } = new();

    /// <summary>
    /// Gets the git executable. By default it is <c>git</c>. A name without a directory is found in the directories of the path of the environment, never in the current directory.
    /// </summary>
    public string GitExecutable { get; init; } = "git";

    /// <summary>
    /// Gets the extensions of the files whose text is read from the repository. By default that is the C# files, whose declarations the analyses compare,
    /// and the MSBuild files, whose elements tell a change that MSBuild reads from one of comments. Every other changed file is reported with its path only.
    /// </summary>
    public ValueArray<string> TextFileExtensions { get; init; } = new[] { ".cs", ".csproj", ".vbproj", ".fsproj", ".proj", ".props", ".targets" };
}
