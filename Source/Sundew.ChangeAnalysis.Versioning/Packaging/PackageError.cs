// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageError.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The reasons packages could not be read.
/// </summary>
/// <param name="Message">The message that describes the error.</param>
public closed partial record PackageError(string Message)
{
    /// <summary>
    /// The path is neither a file nor a folder.
    /// </summary>
    /// <param name="Path">The path.</param>
    public sealed partial record NotFound(string Path) : PackageError($"'{Path}' is neither a package file nor a folder.");

    /// <summary>
    /// The folder has no package: neither .nupkg files nor the .nuspec file of an extracted package.
    /// </summary>
    /// <param name="Path">The path of the folder.</param>
    public sealed partial record NoPackages(string Path) : PackageError($"The folder '{Path}' has no package: no .nupkg file and no .nuspec file.");

    /// <summary>
    /// The file or folder is not a package that can be read.
    /// </summary>
    /// <param name="Path">The path of the package.</param>
    /// <param name="Reason">Why it cannot be read.</param>
    public sealed partial record Invalid(string Path, string Reason) : PackageError($"'{Path}' is not a package that can be read: {Reason}");

    /// <summary>
    /// The same package is there more than once.
    /// </summary>
    /// <param name="Path">The path that was read.</param>
    /// <param name="Id">The id of the package.</param>
    public sealed partial record DuplicatePackage(string Path, string Id) : PackageError($"'{Path}' has the package '{Id}' more than once.");
}
