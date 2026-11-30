// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ReferenceResolver.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildOutput;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Finds the files of the assemblies that an assembly was compiled against, by their file names and the ids of their modules, so that it can be compiled again.
/// The files are looked for in directories: the reference packs and shared runtimes of the .NET installations, the packages, targeting packs and projects that a restore of a project resolved,
/// and any that are given. A file of the right name whose module has another id is another build of it, and is not taken.
/// </summary>
public sealed partial class ReferenceResolver
{
    private const string AssetsFileName = "project.assets.json";
    private const string IntermediateDirectoryName = "obj";
    private const string OutputDirectoryName = "bin";
    private const string ArtifactsDirectoryName = "artifacts";
    private const string PacksDirectoryName = "packs";
    private const string SharedDirectoryName = "shared";
    private const string DotnetRootVariable = "DOTNET_ROOT";
    private const string PackageType = "package";
    private const string ProjectType = "project";
    private static readonly string[] ReferenceExtensions = [".dll", ".exe", ".netmodule", ".winmd"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // The installations and the packages do not change while the tool runs, so their files are listed once for every resolver. The outputs of builds are listed by each resolver.
    private static readonly ConcurrentDictionary<string, Lazy<List<string>>> SharedDirectoryFiles = new(PathComparer);
    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime LastWriteTime), Guid?> ModuleVersionIds = new();
    private readonly List<string> directories;
    private readonly HashSet<string> sharedDirectories;
    private readonly Lazy<Dictionary<string, List<string>>> index;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReferenceResolver"/> class.
    /// </summary>
    /// <param name="directories">The directories whose assemblies, and those of their subdirectories, are looked at.</param>
    public ReferenceResolver(IEnumerable<string> directories)
        : this(directories, [])
    {
    }

    private ReferenceResolver(IEnumerable<string> directories, IEnumerable<string> sharedDirectories)
    {
        var shared = sharedDirectories.ToList();
        this.directories = directories.Concat(shared).Where(Directory.Exists).Select(Normalize).Distinct(PathComparer).ToList();
        this.sharedDirectories = shared.Where(Directory.Exists).Select(Normalize).ToHashSet(PathComparer);
        this.index = new Lazy<Dictionary<string, List<string>>>(this.CreateIndex);
    }

    /// <summary>
    /// Gets the directories that are looked in.
    /// </summary>
    public IReadOnlyList<string> Directories => this.directories;

    /// <summary>
    /// Creates a resolver for the assemblies of a project: the reference packs and the shared runtimes of the .NET installations of the tool and of the build,
    /// the packages, targeting packs and projects that the restore of the project resolved, which its <c>project.assets.json</c> lists, and the specified directories.
    /// The intermediate files of a build that puts its output in <c>artifacts</c> are looked for in the directories from the project up to the repository.
    /// </summary>
    /// <param name="projectFilePath">The path of the project file, or <c>null</c> when it is not known.</param>
    /// <param name="directories">Other directories to look in, such as the output of the build.</param>
    /// <param name="repositoryPath">The root directory of the repository, which the search for the <c>artifacts</c> directory stops at, or <c>null</c>.</param>
    /// <returns>The resolver.</returns>
    public static ReferenceResolver ForProject(string? projectFilePath, IEnumerable<string>? directories = null, string? repositoryPath = null)
    {
        var candidates = new List<string>(directories ?? []);
        var shared = new List<string>();
        foreach (var dotnetRoot in GetDotnetRoots())
        {
            AddInstallation(shared, dotnetRoot);
        }

        if (projectFilePath != null && Path.GetDirectoryName(projectFilePath) is { } projectDirectory)
        {
            var artifactsDirectory = FindArtifactsDirectory(projectFilePath, repositoryPath);
            candidates.Add(Path.Combine(projectDirectory, IntermediateDirectoryName));
            candidates.Add(Path.Combine(projectDirectory, OutputDirectoryName));
            AddArtifacts(candidates, artifactsDirectory, projectFilePath);
            AddRestoredDirectories(candidates, shared, projectFilePath, artifactsDirectory);
        }

        return new ReferenceResolver(candidates, shared);
    }

    /// <summary>
    /// Finds the file of the specified reference.
    /// </summary>
    /// <param name="reference">The reference.</param>
    /// <returns>The path of the file whose module has the id of the reference, or <c>null</c> when none is found.</returns>
    public string? Resolve(CompiledReference reference)
    {
        return this.index.Value.TryGetValue(reference.FileName, out var paths) ? paths.FirstOrDefault(x => GetModuleVersionId(x) == reference.ModuleVersionId) : null;
    }

    private static string Normalize(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static void AddInstallation(List<string> candidates, string? dotnetRoot)
    {
        // A build compiles against the reference packs, and code that compiles in a process, as a test does, against the assemblies of the runtime.
        if (dotnetRoot != null)
        {
            candidates.Add(Path.Combine(dotnetRoot, PacksDirectoryName));
            candidates.Add(Path.Combine(dotnetRoot, SharedDirectoryName));
        }
    }

    private static void AddArtifacts(List<string> candidates, string? artifactsDirectory, string projectFilePath)
    {
        // The artifacts layout names the directories of a project after the name of its project file.
        if (artifactsDirectory != null)
        {
            var name = Path.GetFileNameWithoutExtension(projectFilePath);
            candidates.Add(Path.Combine(artifactsDirectory, IntermediateDirectoryName, name));
            candidates.Add(Path.Combine(artifactsDirectory, OutputDirectoryName, name));
        }
    }

    private static IEnumerable<string> GetDotnetRoots()
    {
        // The installation that has the runtime the tool runs on, shared/Microsoft.NETCore.App/<version> below it, and the one that DOTNET_ROOT names.
        var runtimeRoot = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        if (Directory.Exists(Path.Combine(runtimeRoot, PacksDirectoryName)) || Directory.Exists(Path.Combine(runtimeRoot, SharedDirectoryName)))
        {
            yield return runtimeRoot;
        }

        var root = Environment.GetEnvironmentVariable(DotnetRootVariable);
        if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
        {
            yield return root;
        }
    }

    private static string? FindArtifactsDirectory(string projectFilePath, string? repositoryPath)
    {
        // A build that puts its output in artifacts does so in the directory of the Directory.Build.props that asks for it, which is the project, the repository or one between them.
        var name = Path.GetFileNameWithoutExtension(projectFilePath);
        var stop = repositoryPath == null ? null : Normalize(repositoryPath);
        for (var directory = Path.GetDirectoryName(Path.GetFullPath(projectFilePath)); directory != null; directory = Path.GetDirectoryName(directory))
        {
            var artifactsDirectory = Path.Combine(directory, ArtifactsDirectoryName);
            if (Directory.Exists(Path.Combine(artifactsDirectory, IntermediateDirectoryName, name)))
            {
                return artifactsDirectory;
            }

            if (stop != null && PathComparer.Equals(Normalize(directory), stop))
            {
                break;
            }
        }

        return null;
    }

    private static string? FindAssetsFile(string projectFilePath, string? artifactsDirectory)
    {
        // The restore writes the file below the intermediate directory: obj in the project, artifacts, or elsewhere below the project. The one that the last restore wrote is taken.
        var projectDirectory = Path.GetDirectoryName(projectFilePath)!;
        var candidates = new List<string> { Path.Combine(projectDirectory, IntermediateDirectoryName, AssetsFileName) };
        if (artifactsDirectory != null)
        {
            candidates.Add(Path.Combine(artifactsDirectory, IntermediateDirectoryName, Path.GetFileNameWithoutExtension(projectFilePath), AssetsFileName));
        }

        var existing = candidates.Where(File.Exists).ToList();
        if (existing.Count == 0)
        {
            existing = SafeEnumerate(projectDirectory).Where(x => string.Equals(Path.GetFileName(x), AssetsFileName, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return existing.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    private static void AddRestoredDirectories(List<string> candidates, List<string> shared, string projectFilePath, string? artifactsDirectory)
    {
        if (FindAssetsFile(projectFilePath, artifactsDirectory) is not { } assetsFilePath)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(assetsFilePath));
            var root = document.RootElement;
            var packageFolders = root.TryGetProperty("packageFolders", out var folders) ? folders.EnumerateObject().Select(x => x.Name).ToList() : [];
            var projectDirectory = Path.GetDirectoryName(projectFilePath)!;
            if (root.TryGetProperty("libraries", out var libraries))
            {
                foreach (var library in libraries.EnumerateObject())
                {
                    var type = library.Value.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
                    var path = library.Value.TryGetProperty("path", out var pathElement) ? pathElement.GetString() : null;
                    if (path == null)
                    {
                        continue;
                    }

                    if (type == PackageType)
                    {
                        shared.AddRange(packageFolders.Select(x => Path.Combine(x, path)).Where(Directory.Exists).Take(1));
                    }
                    else if (type == ProjectType)
                    {
                        // A project is compiled against the reference assembly that its build writes below its intermediate directory, or against its output.
                        var referencedProjectFilePath = Path.GetFullPath(Path.Combine(projectDirectory, path));
                        var referencedProjectDirectory = Path.GetDirectoryName(referencedProjectFilePath)!;
                        candidates.Add(Path.Combine(referencedProjectDirectory, IntermediateDirectoryName));
                        candidates.Add(Path.Combine(referencedProjectDirectory, OutputDirectoryName));
                        AddArtifacts(candidates, artifactsDirectory, referencedProjectFilePath);
                    }
                }
            }

            if (root.TryGetProperty("project", out var project) && project.TryGetProperty("frameworks", out var frameworks) && frameworks.ValueKind == JsonValueKind.Object)
            {
                foreach (var framework in frameworks.EnumerateObject())
                {
                    AddFrameworkDirectories(shared, framework, packageFolders);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            // A file that cannot be read leaves the packages to the other directories.
        }
    }

    private static void AddFrameworkDirectories(List<string> shared, JsonProperty framework, List<string> packageFolders)
    {
        // A framework that the installation of the tool has no reference pack for is compiled against a targeting pack that the restore downloaded.
        if (framework.Value.TryGetProperty("downloadDependencies", out var downloads) && downloads.ValueKind == JsonValueKind.Array)
        {
            foreach (var download in downloads.EnumerateArray())
            {
                var name = download.TryGetProperty("name", out var nameElement) ? nameElement.GetString() : null;
                var version = download.TryGetProperty("version", out var versionElement) ? versionElement.GetString()?.Trim('[', ']', '(', ')', ' ').Split(',')[0].Trim() : null;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(version))
                {
                    shared.AddRange(packageFolders.Select(x => Path.Combine(x, name.ToLowerInvariant(), version.ToLowerInvariant())).Where(Directory.Exists).Take(1));
                }
            }
        }

        // The installation that did the build is the one of its runtime identifier graph, sdk/<version>/RuntimeIdentifierGraph.json below it.
        if (framework.Value.TryGetProperty("runtimeIdentifierGraphPath", out var graphElement) && graphElement.GetString() is { Length: > 0 } graphPath)
        {
            AddInstallation(shared, Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(graphPath))));
        }

        // A project for .NET Framework that was built where its developer pack is installed is compiled against the reference assemblies of the machine.
        if (OperatingSystem.IsWindows() && NetFrameworkMoniker().IsMatch(framework.Name) && Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) is { Length: > 0 } programFiles)
        {
            shared.Add(Path.Combine(programFiles, "Reference Assemblies", "Microsoft", "Framework"));
        }
    }

    private static List<string> SafeEnumerate(string directory)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*", options).ToList() : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static List<string> ListReferences(string directory)
    {
        return SafeEnumerate(directory).Where(x => ReferenceExtensions.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).ToList();
    }

    private static Guid? GetModuleVersionId(string path)
    {
        // A file can be rebuilt while the tool runs, so its id is remembered with its size and time.
        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists)
            {
                return null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        return ModuleVersionIds.GetOrAdd((path, file.Length, file.LastWriteTimeUtc), static key =>
        {
            try
            {
                using var stream = File.OpenRead(key.Path);
                using var peReader = new PEReader(stream);
                if (!peReader.HasMetadata)
                {
                    return null;
                }

                var reader = peReader.GetMetadataReader();
                return reader.GetGuid(reader.GetModuleDefinition().Mvid);
            }
            catch (Exception exception) when (exception is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return null;
            }
        });
    }

    [GeneratedRegex(@"^net[1-4][0-9]*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NetFrameworkMoniker();

    private Dictionary<string, List<string>> CreateIndex()
    {
        // A file that is below more than one of the directories is listed once.
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(PathComparer);
        foreach (var directory in this.directories)
        {
            var files = this.sharedDirectories.Contains(directory) ? SharedDirectoryFiles.GetOrAdd(directory, static x => new Lazy<List<string>>(() => ListReferences(x))).Value : ListReferences(directory);
            foreach (var path in files.Where(seen.Add))
            {
                var fileName = Path.GetFileName(path);
                if (!index.TryGetValue(fileName, out var paths))
                {
                    paths = [];
                    index.Add(fileName, paths);
                }

                paths.Add(path);
            }
        }

        return index;
    }
}
