// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildOutputReader.cs" company="Sundews">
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
using System.Text.Json;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// Finds the projects of a build output from the assemblies that a build compiled them to, without anything taking part in the build:
/// the build of a project puts its assembly in its output directory, with those of the projects it references and their debug information.
/// </summary>
public static class BuildOutputReader
{
    private const string DependenciesFileExtension = ".deps.json";
    private const string ProjectFileExtension = ".csproj";
    private const string GitDirectoryName = ".git";

    private static readonly string[] AssemblyExtensions = [".dll", ".exe"];
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];

    /// <summary>
    /// Finds the projects of the specified directory. The build of an application or a test project writes which libraries it depends on next to its assembly,
    /// and which of them are projects, and the assembly of a project was compiled from source files that are still there, which the assemblies of packages were not.
    /// </summary>
    /// <param name="directory">The full path of the directory that contains the assemblies and their debug information.</param>
    /// <param name="sourceRoots">The directories that the build wrote other paths for in the debug information.</param>
    /// <param name="rootAssemblyName">The name of the assembly of the project that was built, or <c>null</c> to find it from the dependencies files.</param>
    /// <returns>The projects. A project is either an assembly whose debug information names source files that exist, or one that a dependencies file names as a project.</returns>
    public static BuildOutputProjects FindProjects(string directory, IEnumerable<SourceRoot> sourceRoots, string? rootAssemblyName = null)
    {
        var orderedSourceRoots = SourceRoot.Order(sourceRoots);

        // The build of an application or a test project writes which libraries it depends on next to its assembly, and which of them are projects.
        // That is the project that was built: it references every project the file names, also those its assembly does not use.
        var (dependenciesFilePath, projectAssemblyFileNames) = FindDependenciesFile(directory, rootAssemblyName);

        // Otherwise the assembly of a project was compiled from source files that are still there, which the assemblies of packages were not.
        var projects = new List<BuildOutputProject>();
        foreach (var filePath in Directory.EnumerateFiles(directory).Where(x => AssemblyExtensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (TryGetAssemblyName(filePath) is not { } assemblyName || projects.Any(x => x.AssemblyName == assemblyName))
            {
                continue;
            }

            var debugInformation = DebugInformation.ReadFor(filePath).Map(orderedSourceRoots);
            if (HasSourceFiles(debugInformation))
            {
                projects.Add(new BuildOutputProject(assemblyName, filePath, null, debugInformation, SourceFilesStatus.Known));
            }
            else if (projectAssemblyFileNames.Contains(Path.GetFileName(filePath)))
            {
                // What the files of a project without debug information declare is not known. Its project file is found by its name.
                projects.Add(new BuildOutputProject(assemblyName, filePath, FindProjectFile(directory, assemblyName), WithoutSourceFiles(debugInformation), GetStatus(debugInformation)));
            }
        }

        rootAssemblyName ??= dependenciesFilePath == null ? null : GetAssemblyName(dependenciesFilePath);
        return new BuildOutputProjects(projects.ToValueArray(), projects.Any(x => x.AssemblyName == rootAssemblyName) ? rootAssemblyName : null);
    }

    /// <summary>
    /// Gets the specified projects from the assemblies of the specified directory.
    /// </summary>
    /// <param name="directory">The full path of the directory that contains the assemblies and their debug information.</param>
    /// <param name="projects">The names of the assemblies of the projects and the paths of their project files, if they are known.</param>
    /// <param name="sourceRoots">The directories that the build wrote other paths for in the debug information.</param>
    /// <param name="rootAssemblyName">The name of the assembly of the project that was built, or <c>null</c> when it is not known.</param>
    /// <returns>The projects, the first of each name, in the order they were given.</returns>
    public static BuildOutputProjects GetProjects(string directory, IEnumerable<(string AssemblyName, string? ProjectFilePath)> projects, IEnumerable<SourceRoot> sourceRoots, string? rootAssemblyName = null)
    {
        var orderedSourceRoots = SourceRoot.Order(sourceRoots);
        var result = new List<BuildOutputProject>();
        foreach (var (projectAssemblyName, projectFilePath) in projects)
        {
            if (result.Any(x => x.AssemblyName == projectAssemblyName))
            {
                continue;
            }

            var (filePath, assemblyName) = AssemblyExtensions
                .Select(x => Path.Combine(directory, projectAssemblyName + x))
                .Select(x => (FilePath: x, AssemblyName: File.Exists(x) ? TryGetAssemblyName(x) : null))
                .FirstOrDefault(x => x.AssemblyName != null);
            if (assemblyName == null)
            {
                result.Add(new BuildOutputProject(projectAssemblyName, null, projectFilePath, DebugInformation.None, SourceFilesStatus.NoAssembly));
                continue;
            }

            // Paths of source files that are not there cannot be those of changed files, so they say nothing.
            // The name of an assembly is what other assemblies refer to it by, which the name of its file does not have to be.
            var debugInformation = DebugInformation.ReadFor(filePath).Map(orderedSourceRoots);
            result.Add(HasSourceFiles(debugInformation)
                ? new BuildOutputProject(assemblyName, filePath, projectFilePath, debugInformation, SourceFilesStatus.Known)
                : new BuildOutputProject(assemblyName, filePath, projectFilePath, WithoutSourceFiles(debugInformation), GetStatus(debugInformation)));
        }

        return new BuildOutputProjects(result.ToValueArray(), rootAssemblyName);
    }

    /// <summary>
    /// Finds the project file of an assembly by its name: the project file of that name in the repository that contains the specified directory, outside the output directories of builds.
    /// </summary>
    /// <param name="directory">A directory inside the repository, such as the output directory of a build.</param>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <returns>The path of the project file, or <c>null</c> when the directory is not in a repository, or the repository has no project file of that name or more than one.</returns>
    public static string? FindProjectFile(string directory, string assemblyName)
    {
        // The project files are in the repository, which the output directory of a build normally is in.
        for (var current = directory; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if (Directory.Exists(Path.Combine(current, GitDirectoryName)) || File.Exists(Path.Combine(current, GitDirectoryName)))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                var repositoryDirectory = current;
                var projectFiles = Directory.EnumerateFiles(current, assemblyName + ProjectFileExtension, options)
                    .Where(x => !x.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => OutputDirectoryNames.Contains(segment, StringComparer.OrdinalIgnoreCase)))
                    .Where(x => !IsInNestedRepository(x, repositoryDirectory))
                    .Take(2)
                    .ToList();
                return projectFiles.Count == 1 ? projectFiles[0] : null;
            }
        }

        return null;
    }

    private static bool IsInNestedRepository(string filePath, string repositoryDirectory)
    {
        // A directory below the repository with .git of its own is another repository, a submodule or a worktree, such as a copy of the repository that a tool works in.
        for (var directory = Path.GetDirectoryName(filePath); directory != null && directory.Length > repositoryDirectory.Length; directory = Path.GetDirectoryName(directory))
        {
            var gitPath = Path.Combine(directory, GitDirectoryName);
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return true;
            }
        }

        return false;
    }

    private static (string? FilePath, HashSet<string> ProjectAssemblyFileNames) FindDependenciesFile(string directory, string? rootAssemblyName)
    {
        if (rootAssemblyName != null)
        {
            var filePath = Path.Combine(directory, rootAssemblyName + DependenciesFileExtension);
            return File.Exists(filePath) ? (filePath, ReadProjectAssemblyFileNames(filePath)) : (null, []);
        }

        // A project that references an application gets the dependencies file of that application too. The one of the project that was built names the others,
        // and a directory where no file names all the others does not say which of them was built.
        var files = Directory.GetFiles(directory, "*" + DependenciesFileExtension).Order(StringComparer.Ordinal).Select(x => (FilePath: x, ProjectAssemblyFileNames: ReadProjectAssemblyFileNames(x))).ToArray();
        var rootFiles = files.Where(file => files.All(other => other.FilePath == file.FilePath || file.ProjectAssemblyFileNames.Any(x => Path.GetFileNameWithoutExtension(x) == GetAssemblyName(other.FilePath)))).Take(2).ToArray();
        return rootFiles.Length == 1 ? rootFiles[0] : (null, []);
    }

    private static string GetAssemblyName(string dependenciesFilePath)
    {
        return Path.GetFileName(dependenciesFilePath)[..^DependenciesFileExtension.Length];
    }

    private static HashSet<string> ReadProjectAssemblyFileNames(string dependenciesFilePath)
    {
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(dependenciesFilePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("libraries", out var libraries) || !root.TryGetProperty("targets", out var targets))
            {
                return fileNames;
            }

            foreach (var target in targets.EnumerateObject())
            {
                foreach (var library in target.Value.EnumerateObject())
                {
                    if (libraries.TryGetProperty(library.Name, out var description)
                        && description.TryGetProperty("type", out var type) && type.GetString() == "project"
                        && library.Value.TryGetProperty("runtime", out var runtime))
                    {
                        foreach (var asset in runtime.EnumerateObject())
                        {
                            fileNames.Add(Path.GetFileName(asset.Name));
                        }
                    }
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A file that cannot be read says nothing, and the projects are found by their source files.
        }

        return fileNames;
    }

    private static bool HasSourceFiles(DebugInformation debugInformation)
    {
        return debugInformation.Documents.Any(x => Path.IsPathRooted(x) && File.Exists(x));
    }

    private static SourceFilesStatus GetStatus(DebugInformation debugInformation)
    {
        return debugInformation.Documents.IsEmpty ? SourceFilesStatus.NoDebugInformation : SourceFilesStatus.NoneExist;
    }

    private static DebugInformation WithoutSourceFiles(DebugInformation debugInformation)
    {
        return debugInformation with { Documents = ImmutableArray<string>.Empty, EmbeddedDocuments = ImmutableDictionary<string, string>.Empty };
    }

    private static string? TryGetAssemblyName(string filePath)
    {
        // A file with the extension of an assembly may be something else, such as the executable that starts an application.
        try
        {
            using var stream = File.OpenRead(filePath);
            using var peReader = new PEReader(stream);
            if (!peReader.HasMetadata)
            {
                return null;
            }

            var reader = peReader.GetMetadataReader();
            return reader.IsAssembly ? reader.GetString(reader.GetAssemblyDefinition().Name) : null;
        }
        catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}
