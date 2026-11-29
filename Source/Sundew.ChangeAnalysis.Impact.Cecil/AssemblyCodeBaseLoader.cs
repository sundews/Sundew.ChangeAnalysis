// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyCodeBaseLoader.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Loads a code base from the assemblies that a build compiled its projects to, so that it can be analyzed without compiling anything and without anything taking part in the build.
/// The assemblies are those of a directory, such as the output directory of a test project: the build puts the assembly of the project there, those of the projects it references and their debug information.
/// </summary>
public static class AssemblyCodeBaseLoader
{
    private const string DependenciesFileExtension = ".deps.json";
    private const string ProjectFileExtension = ".csproj";
    private const string GitDirectoryName = ".git";

    private static readonly string[] AssemblyExtensions = [".dll", ".exe"];
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];

    /// <summary>
    /// Loads the projects of the specified directory from their assemblies, without blocking the caller.
    /// </summary>
    /// <param name="directory">The path of the directory that contains the assemblies and their debug information.</param>
    /// <param name="entryPointProviders">The providers of the entry points that are looked for in the assemblies.</param>
    /// <param name="options">The options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The code base, or the reason it could not be loaded.</returns>
    public static Task<R<AssemblyCodeBase, AssemblyLoadError>> LoadAsync(
        string directory,
        IEnumerable<IAssemblyEntryPointProvider> entryPointProviders,
        AssemblyLoadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Load(directory, entryPointProviders, options, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Loads the projects of the specified directory from their assemblies.
    /// </summary>
    /// <param name="directory">The path of the directory that contains the assemblies and their debug information.</param>
    /// <param name="entryPointProviders">The providers of the entry points that are looked for in the assemblies.</param>
    /// <param name="options">The options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The code base, or the reason it could not be loaded.</returns>
    public static R<AssemblyCodeBase, AssemblyLoadError> Load(
        string directory,
        IEnumerable<IAssemblyEntryPointProvider> entryPointProviders,
        AssemblyLoadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(directory);
        if (!Directory.Exists(fullPath))
        {
            return R.Error(AssemblyLoadError._DirectoryNotFound(fullPath));
        }

        options ??= AssemblyLoadOptions.Default;
        var sourceRoots = SourceRoot.Order(options.SourceRoots);
        var diagnostics = new List<string>();
        var (projects, rootAssemblyName) = options.Projects.IsEmpty
            ? FindProjects(fullPath, sourceRoots, options.RootAssemblyName, diagnostics)
            : (GetProjects(fullPath, options.Projects, sourceRoots, diagnostics), options.RootAssemblyName);
        if (projects.Count == 0)
        {
            return R.Error(AssemblyLoadError._NoProjects(fullPath));
        }

        // Reading an assembly does not depend on reading another one, and it is what loading spends its time on.
        var assemblyNames = projects.Select(x => x.AssemblyName).ToArray();
        var providers = entryPointProviders.ToArray();
        var results = projects.AsParallel().AsOrdered().WithCancellation(cancellationToken)
            .Select(x => CreateIndex(x, assemblyNames, providers, fullPath, x.AssemblyName == rootAssemblyName))
            .ToArray();
        if (results.FirstOrDefault(x => x.Error != null).Error is { } error)
        {
            return R.Error(error);
        }

        var sourceTexts = AssemblySourceTextProvider.Create(projects.Where(x => x.AssemblyFilePath != null).Select(x => (x.AssemblyFilePath!, x.DebugInformation)));
        return R.Success(new AssemblyCodeBase(new CodeBaseIndex(results.Select(x => x.Index!).ToValueArray()) { SourceTexts = sourceTexts }, diagnostics.ToValueArray(), rootAssemblyName));
    }

    private static (ProjectIndex? Index, AssemblyLoadError? Error) CreateIndex(Project project, string[] assemblyNames, IAssemblyEntryPointProvider[] entryPointProviders, string directory, bool isRoot)
    {
        if (project.AssemblyFilePath == null)
        {
            // Nothing is known about the project but that the projects that reference it depend on it.
            return (new ProjectIndex(
                project.AssemblyName,
                project.ProjectFilePath,
                string.Empty,
                ImmutableArray<string>.Empty,
                ImmutableArray<string>.Empty,
                ImmutableArray<IndexedSymbol>.Empty,
                ImmutableArray<IndexedFile>.Empty,
                ImmutableArray<IndexedDependency>.Empty,
                ImmutableArray<IndexedEntryPoint>.Empty), null);
        }

        try
        {
            // The project that was built references the other projects, also those it does not use, which its assembly does not say.
            return (AssemblyIndexer.Create(project.AssemblyFilePath, project.DebugInformation, assemblyNames, entryPointProviders, [directory], project.ProjectFilePath, isRoot ? assemblyNames : null), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, AssemblyLoadError._InvalidAssembly(project.AssemblyFilePath, exception.Message));
        }
    }

    private static (List<Project> Projects, string? RootAssemblyName) FindProjects(string directory, IReadOnlyList<SourceRoot> sourceRoots, string? rootAssemblyName, List<string> diagnostics)
    {
        // The build of an application or a test project writes which libraries it depends on next to its assembly, and which of them are projects.
        // That is the project that was built: it references every project the file names, also those its assembly does not use.
        var (dependenciesFilePath, projectAssemblyFileNames) = FindDependenciesFile(directory, rootAssemblyName);

        // Otherwise the assembly of a project was compiled from source files that are still there, which the assemblies of packages were not.
        var projects = new List<Project>();
        foreach (var filePath in Directory.EnumerateFiles(directory).Where(x => AssemblyExtensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (TryGetAssemblyName(filePath) is not { } assemblyName || projects.Any(x => x.AssemblyName == assemblyName))
            {
                continue;
            }

            var debugInformation = DebugInformation.ReadFor(filePath).Map(sourceRoots);
            if (HasSourceFiles(debugInformation))
            {
                projects.Add(new Project(assemblyName, filePath, null, debugInformation));
            }
            else if (projectAssemblyFileNames.Contains(Path.GetFileName(filePath)))
            {
                // What the files of a project without debug information declare is not known. Its project file is found by its name.
                var projectFilePath = FindProjectFileByName(directory, assemblyName);
                var reason = debugInformation.Documents.IsEmpty ? "has no debug information" : "has debug information that names no source file that exists";
                var consequence = projectFilePath == null
                    ? "what a change of its source files impacts is not known"
                    : "a change of a source file in the directory of the project impacts the project as a whole";
                diagnostics.Add($"The assembly of the project {assemblyName} {reason}, so {consequence}.");
                projects.Add(new Project(assemblyName, filePath, projectFilePath, debugInformation with { Documents = ImmutableArray<string>.Empty, EmbeddedDocuments = ImmutableDictionary<string, string>.Empty }));
            }
        }

        rootAssemblyName ??= dependenciesFilePath == null ? null : GetAssemblyName(dependenciesFilePath);
        return (projects, projects.Any(x => x.AssemblyName == rootAssemblyName) ? rootAssemblyName : null);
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

    private static string? FindProjectFileByName(string directory, string assemblyName)
    {
        // The project files are in the repository, which the output directory of a build normally is in.
        for (var current = directory; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if (Directory.Exists(Path.Combine(current, GitDirectoryName)) || File.Exists(Path.Combine(current, GitDirectoryName)))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                var projectFiles = Directory.EnumerateFiles(current, assemblyName + ProjectFileExtension, options)
                    .Where(x => !x.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => OutputDirectoryNames.Contains(segment, StringComparer.OrdinalIgnoreCase)))
                    .Take(2)
                    .ToList();
                return projectFiles.Count == 1 ? projectFiles[0] : null;
            }
        }

        return null;
    }

    private static List<Project> GetProjects(string directory, ImmutableArray<AssemblyProject> assemblyProjects, IReadOnlyList<SourceRoot> sourceRoots, List<string> diagnostics)
    {
        var projects = new List<Project>();
        foreach (var assemblyProject in assemblyProjects)
        {
            if (projects.Any(x => x.AssemblyName == assemblyProject.AssemblyName))
            {
                continue;
            }

            var consequence = assemblyProject.ProjectFilePath == null
                ? "what a change of its source files impacts is not known"
                : "a change of a source file in the directory of the project impacts the project as a whole";
            var (filePath, assemblyName) = AssemblyExtensions
                .Select(x => Path.Combine(directory, assemblyProject.AssemblyName + x))
                .Select(x => (FilePath: x, AssemblyName: File.Exists(x) ? TryGetAssemblyName(x) : null))
                .FirstOrDefault(x => x.AssemblyName != null);
            if (assemblyName == null)
            {
                diagnostics.Add($"The assembly of the project {assemblyProject.AssemblyName} is not in '{directory}', so {consequence}.");
                projects.Add(new Project(assemblyProject.AssemblyName, null, assemblyProject.ProjectFilePath, DebugInformation.None));
                continue;
            }

            var debugInformation = DebugInformation.ReadFor(filePath).Map(sourceRoots);
            if (!HasSourceFiles(debugInformation))
            {
                // Paths of source files that are not there cannot be those of changed files, so they say nothing.
                var reason = debugInformation.Documents.IsEmpty ? "has no debug information" : "has debug information that names no source file that exists";
                diagnostics.Add($"The assembly of the project {assemblyProject.AssemblyName} {reason}, so {consequence}.");
                debugInformation = debugInformation with { Documents = ImmutableArray<string>.Empty, EmbeddedDocuments = ImmutableDictionary<string, string>.Empty };
            }

            // The name of an assembly is what other assemblies refer to it by, which the name of its file does not have to be.
            projects.Add(new Project(assemblyName, filePath, assemblyProject.ProjectFilePath, debugInformation));
        }

        return projects;
    }

    private static bool HasSourceFiles(DebugInformation debugInformation)
    {
        return debugInformation.Documents.Any(x => Path.IsPathRooted(x) && File.Exists(x));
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

    private sealed record Project(string AssemblyName, string? AssemblyFilePath, string? ProjectFilePath, DebugInformation DebugInformation);
}
