// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectFiles.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Finds the project files that a path names: those of a solution (.slnx or .sln), a project file, or those below a folder.
/// </summary>
public static partial class ProjectFiles
{
    private const string XmlSolutionExtension = ".slnx";
    private const string SolutionExtension = ".sln";
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Finds the project files of a path: a solution (.slnx or .sln), a project file (.csproj, .fsproj or .vbproj), or a folder, below which every project file is taken,
    /// except those in the output of builds (bin and obj) and in hidden folders, such as .git.
    /// A project that a solution names and that does not exist is left out, and a note tells it.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The full paths of the project files, ordered by their paths, and notes about what was left out, or why the path could not be read.</returns>
    public static R<(ValueArray<string> ProjectFilePaths, ValueArray<string> Notes), ProjectError> Find(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (Directory.Exists(fullPath))
        {
            return R.Success((Scan(fullPath), ValueArray<string>.Empty));
        }

        if (!File.Exists(fullPath))
        {
            return R.Error(ProjectError._NotFound(path));
        }

        if (IsProjectFile(fullPath))
        {
            return R.Success((new[] { fullPath }.ToValueArray(), ValueArray<string>.Empty));
        }

        var extension = Path.GetExtension(fullPath);
        string[] paths;
        try
        {
            var text = File.ReadAllText(fullPath);
            if (string.Equals(extension, XmlSolutionExtension, StringComparison.OrdinalIgnoreCase))
            {
                paths = ReadXmlSolution(text);
            }
            else if (string.Equals(extension, SolutionExtension, StringComparison.OrdinalIgnoreCase))
            {
                paths = ReadSolution(text);
            }
            else
            {
                return R.Error(ProjectError._NotFound(path));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            return R.Error(ProjectError._InvalidSolution(fullPath, exception.Message));
        }

        // The paths of a solution are relative to its directory, written with the separator of the platform that wrote it.
        var directory = Path.GetDirectoryName(fullPath)!;
        var projectFilePaths = new List<string>();
        var notes = new List<string>();
        foreach (var projectPath in paths.Where(IsProjectFile))
        {
            var projectFilePath = Path.GetFullPath(Path.Combine(directory, projectPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(projectFilePath))
            {
                projectFilePaths.Add(projectFilePath);
            }
            else
            {
                notes.Add($"The solution {fullPath} names the project {projectPath}, which does not exist, so it is left out.");
            }
        }

        return R.Success((projectFilePaths.Distinct(PathComparer).Order(StringComparer.Ordinal).ToValueArray(), notes.ToValueArray()));
    }

    /// <summary>
    /// Finds the project files below a folder, except those in the output of builds (bin and obj) and in hidden folders, such as .git.
    /// </summary>
    /// <param name="directory">The full path of the folder.</param>
    /// <returns>The full paths of the project files, ordered by their paths.</returns>
    public static ValueArray<string> Scan(string directory)
    {
        var projectFilePaths = new List<string>();
        var directories = new Stack<string>();
        directories.Push(directory);
        while (directories.TryPop(out var current))
        {
            try
            {
                projectFilePaths.AddRange(Directory.EnumerateFiles(current).Where(IsProjectFile));
                foreach (var subdirectory in Directory.EnumerateDirectories(current))
                {
                    var name = Path.GetFileName(subdirectory);
                    if (name.StartsWith('.') || OutputDirectoryNames.Contains(name, StringComparer.OrdinalIgnoreCase) || new DirectoryInfo(subdirectory).LinkTarget != null)
                    {
                        continue;
                    }

                    directories.Push(subdirectory);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read is passed over, as a build would not find its projects either.
            }
        }

        return projectFilePaths.Order(StringComparer.Ordinal).ToValueArray();
    }

    /// <summary>
    /// Gets a value indicating whether a path is that of a project file of a language that the SDK builds: C#, F# or Visual Basic.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns><c>true</c> when it is.</returns>
    public static bool IsProjectFile(string path)
    {
        return ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    private static string[] ReadXmlSolution(string text)
    {
        // A project is a Project element, at the root of the solution or in a Folder element.
        return XDocument.Parse(text).Descendants().Where(x => x.Name.LocalName == "Project").Select(x => x.Attribute("Path")?.Value).OfType<string>().ToArray();
    }

    private static string[] ReadSolution(string text)
    {
        // A project is a line such as Project("{type}") = "Shop", "Shop\Shop.csproj", "{id}". A solution folder is one too, with its name as its path.
        return SolutionProjectExpression().Matches(text).Select(x => x.Groups["path"].Value).ToArray();
    }

    [GeneratedRegex("""^\s*Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"(?<path>[^"]*)"\s*,""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SolutionProjectExpression();
}
