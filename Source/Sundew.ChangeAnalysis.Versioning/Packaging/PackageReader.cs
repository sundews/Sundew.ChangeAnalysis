// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageReader.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;

/// <summary>
/// Reads packages from .nupkg files, from folders of .nupkg files and from the folders of extracted packages, such as those of the global packages folder.
/// </summary>
public static class PackageReader
{
    private const string PackageExtension = ".nupkg";
    private const string LegacySymbolsPackageExtension = ".symbols.nupkg";
    private const string SymbolsPackageExtension = ".snupkg";
    private const string SymbolsExtension = ".pdb";
    private const string ManifestExtension = ".nuspec";
    private const string ReferenceFolder = "ref/";
    private const string LibraryFolder = "lib/";
    private const string ToolsFolder = "tools/";
    private const string DocumentationExtension = ".xml";
    private const string DependenciesExtension = ".deps.json";
    private const string VersionPlaceholder = "{version}";
    private const string ToolSettingsFile = "DotnetToolSettings.xml";
    private const string AnalyzersFolder = "analyzers/";
    private const string EmptyFolderFile = "_._";
    private const string ToolPackageType = "DotnetTool";
    private static readonly string[] MSBuildFolders = ["build/", "buildTransitive/", "buildMultiTargeting/"];
    private static readonly string[] MSBuildExtensions = [".props", ".targets"];
    private static readonly string[] CompileOrRuntimeExtensions = [".dll", ".exe", ".winmd", ".pdb"];
    private static readonly string[] CompileAll = ["Compile", "All"];

    // The parts of a manifest that are compared on their own, or that differ in every build like the commit of the repository.
    private static readonly string[] LineEndingSensitiveExtensions = [".sh", ".bash", ".zsh", ".fish", ".bat", ".cmd"];
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> SeparateMetadata = new(StringComparer.Ordinal) { "id", "version", "dependencies", "frameworkReferences" };

    /// <summary>
    /// Reads the packages of a path: a .nupkg file, a folder of .nupkg files, or the folder of an extracted package, which has a .nuspec file.
    /// Symbol packages in a folder are not read.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The packages, ordered by id, or why they could not be read.</returns>
    public static R<ValueArray<Package>, PackageError> Read(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath) || (Directory.Exists(fullPath) && Directory.GetFiles(fullPath, "*" + ManifestExtension).Length > 0))
        {
            return ReadPackage(fullPath).TryGet(out var package, out var error) ? R.Success(new[] { package }.ToValueArray()) : R.Error(error);
        }

        if (!Directory.Exists(fullPath))
        {
            return R.Error(PackageError._NotFound(path));
        }

        var packageFiles = Directory.GetFiles(fullPath, "*" + PackageExtension)
            .Where(x => x.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase) && !x.EndsWith(LegacySymbolsPackageExtension, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (packageFiles.Length == 0)
        {
            return R.Error(PackageError._NoPackages(path));
        }

        var packages = new List<Package>();
        foreach (var packageFile in packageFiles)
        {
            if (!ReadPackage(packageFile).TryGet(out var package, out var error))
            {
                return R.Error(error);
            }

            if (packages.Any(x => string.Equals(x.Id, package.Id, StringComparison.OrdinalIgnoreCase)))
            {
                return R.Error(PackageError._DuplicatePackage(path, package.Id));
            }

            packages.Add(package);
        }

        return R.Success(packages.OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToValueArray());
    }

    /// <summary>
    /// Reads one package: a .nupkg file, or the folder of an extracted package.
    /// </summary>
    /// <param name="path">The path of the file or folder.</param>
    /// <returns>The package, or why it could not be read.</returns>
    public static R<Package, PackageError> ReadPackage(string path)
    {
        var fullPath = Path.GetFullPath(path);
        try
        {
            if (File.Exists(fullPath))
            {
                // The build packs the debug information of a package into a symbol package of the same name beside it.
                var symbolsPath = Path.ChangeExtension(fullPath, SymbolsPackageExtension);
                return Create(fullPath, ReadArchive(fullPath), File.Exists(symbolsPath) ? ReadArchive(symbolsPath) : []);
            }

            return Directory.Exists(fullPath) ? Create(fullPath, ReadFolder(fullPath), []) : R.Error(PackageError._NotFound(path));
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or XmlException or UnauthorizedAccessException or BadImageFormatException)
        {
            return R.Error(PackageError._Invalid(path, exception.Message));
        }
    }

    /// <summary>
    /// Gets the hash of the content of a packed file, as it is compared with the file of another version of the package.
    /// The line endings of a text file are those of the checkout that it was packed from, and the members of a documentation file are in the order the compiler wrote them, so neither counts.
    /// A file that a tool runs with, such as its .deps.json, names the version of the package and of the projects it references, which change with every version and not with the code.
    /// </summary>
    /// <param name="entryPath">The path of the file in the package.</param>
    /// <param name="content">The content.</param>
    /// <param name="version">The version of the package as its manifest writes it.</param>
    /// <returns>The hash.</returns>
    internal static string GetHash(string entryPath, byte[] content, string version)
    {
        return Convert.ToHexString(SHA256.HashData(Normalize(entryPath, content, version)));
    }

    /// <summary>
    /// Gets the hash of a file of the repository in the form that <see cref="GetHash"/> gives a packed file, so that a changed file can be told to be one that a package packs.
    /// </summary>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="content">The content.</param>
    /// <returns>The hash.</returns>
    internal static string GetHashOfFile(string fileName, byte[] content)
    {
        return GetHash(fileName, content, string.Empty);
    }

    private static List<(string Path, byte[] Content)> ReadArchive(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entries = new List<(string Path, byte[] Content)>();
        foreach (var entry in archive.Entries.Where(x => x.Name.Length > 0))
        {
            // The packaging escapes the characters of a path that a URI cannot have.
            var entryPath = Uri.UnescapeDataString(entry.FullName).Replace('\\', '/');
            if (IsPackagingFile(entryPath))
            {
                continue;
            }

            using var stream = entry.Open();
            using var memoryStream = new MemoryStream();
            stream.CopyTo(memoryStream);
            entries.Add((entryPath, memoryStream.ToArray()));
        }

        return entries;
    }

    private static List<(string Path, byte[] Content)> ReadFolder(string path)
    {
        var entries = new List<(string Path, byte[] Content)>();
        foreach (var filePath in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            var entryPath = Path.GetRelativePath(path, filePath).Replace('\\', '/');

            // An extracted package in the global packages folder has the package file itself and the files of the extraction beside it.
            if (IsPackagingFile(entryPath) || entryPath.EndsWith(PackageExtension, StringComparison.OrdinalIgnoreCase) || entryPath.EndsWith(".sha512", StringComparison.OrdinalIgnoreCase) || entryPath.EndsWith(".nupkg.metadata", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add((entryPath, File.ReadAllBytes(filePath)));
        }

        return entries;
    }

    private static bool IsPackagingFile(string entryPath)
    {
        return entryPath == "[Content_Types].xml" || entryPath == ".signature.p7s" || entryPath.StartsWith("_rels/", StringComparison.Ordinal) || entryPath.StartsWith("package/", StringComparison.Ordinal);
    }

    private static R<Package, PackageError> Create(string path, List<(string Path, byte[] Content)> entries, List<(string Path, byte[] Content)> symbolEntries)
    {
        var manifests = entries.Where(x => !x.Path.Contains('/', StringComparison.Ordinal) && x.Path.EndsWith(ManifestExtension, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (manifests.Length != 1)
        {
            return R.Error(PackageError._Invalid(path, manifests.Length == 0 ? "it has no .nuspec file." : "it has more than one .nuspec file."));
        }

        var manifestPath = manifests[0].Path;
        using var manifestStream = new MemoryStream(manifests[0].Content);
        var metadata = XDocument.Load(manifestStream).Root?.Elements().FirstOrDefault(x => x.Name.LocalName == "metadata");
        var id = GetElement(metadata, "id")?.Value.Trim();
        var versionText = GetElement(metadata, "version")?.Value.Trim();
        if (metadata == null || string.IsNullOrEmpty(id) || !NuGetVersion.TryParse(versionText, out var version))
        {
            return R.Error(PackageError._Invalid(path, "its .nuspec file has no id or no valid version."));
        }

        var compileFolder = entries.Any(x => GetFramework(x.Path, ReferenceFolder) != null) ? ReferenceFolder : LibraryFolder;
        var debugInformation = ReadDebugInformation(entries, symbolEntries);

        var frameworks = new Dictionary<NuGetFramework, List<PackageAssembly>>();
        var files = new List<PackedFile>();
        foreach (var (entryPath, content) in entries)
        {
            if (entryPath == manifestPath)
            {
                continue;
            }

            if (GetFramework(entryPath, compileFolder) is { } framework)
            {
                var assemblies = frameworks.TryGetValue(framework, out var list) ? list : frameworks[framework] = [];
                if (entryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && IsAssembly(content))
                {
                    assemblies.Add(new PackageAssembly(entryPath, ImmutableArray.Create(content)));
                    continue;
                }
            }

            // Assemblies for compiling and running change with every build, and what matters of them is compared as their API.
            if (IsCompileOrRuntimeFile(entryPath) || Path.GetFileName(entryPath) == EmptyFolderFile)
            {
                continue;
            }

            // The assemblies that a tool runs with are files of the package: whether a comparison leaves out those that the build compiled, because their sources are compared, is up to it.
            files.Add(new PackedFile(entryPath, GetHash(entryPath, content, versionText!)));
        }

        var otherContracts = OtherContracts.None;
        if (GetElement(metadata, "packageTypes")?.Elements().Any(x => string.Equals(x.Attribute("name")?.Value, ToolPackageType, StringComparison.OrdinalIgnoreCase)) == true)
        {
            otherContracts |= OtherContracts.CommandLine;
        }

        if (entries.Any(x => MSBuildFolders.Any(folder => x.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) && MSBuildExtensions.Any(extension => x.Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))))
        {
            otherContracts |= OtherContracts.MSBuild;
        }

        if (entries.Any(x => x.Path.StartsWith(AnalyzersFolder, StringComparison.OrdinalIgnoreCase)))
        {
            otherContracts |= OtherContracts.Analyzers;
        }

        return R.Success(new Package(
            id,
            version,
            GetElement(metadata, "repository")?.Attribute("commit")?.Value,
            frameworks.Select(x => new PackageFramework(x.Key, x.Value.OrderBy(assembly => assembly.Path, StringComparer.Ordinal).ToValueArray())).OrderBy(x => x.Name, StringComparer.Ordinal).ToValueArray(),
            ReadDependencyGroups(metadata),
            ReadMetadata(metadata),
            files.OrderBy(x => x.Path, StringComparer.Ordinal).ToValueArray(),
            otherContracts,
            path) { DebugInformation = debugInformation });
    }

    private static byte[] Normalize(string entryPath, byte[] content, string version)
    {
        // A file with a zero byte, or one that is not UTF-8, is not text, and is compared as it is.
        string text;
        try
        {
            text = Array.IndexOf(content, (byte)0) >= 0 ? string.Empty : StrictUtf8.GetString(content);
        }
        catch (ArgumentException)
        {
            return content;
        }

        if (text.Length == 0)
        {
            return content;
        }

        // The line endings of a text file are those that git checked it out with, except for scripts, whose interpreters read them, and files without an extension, which may be scripts.
        var extension = Path.GetExtension(entryPath);
        if (extension.Length > 0 && !LineEndingSensitiveExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        if (entryPath.EndsWith(DocumentationExtension, StringComparison.OrdinalIgnoreCase) && SortDocumentation(text) is { } sorted)
        {
            text = sorted;
        }
        else if (version.Length > 0 && entryPath.StartsWith(ToolsFolder, StringComparison.OrdinalIgnoreCase) && entryPath.EndsWith(DependenciesExtension, StringComparison.OrdinalIgnoreCase) && ReplaceProjectVersions(text, version) is { } replaced)
        {
            text = replaced;
        }

        return System.Text.Encoding.UTF8.GetBytes(text);
    }

    private static string? ReplaceProjectVersions(string text, string version)
    {
        // The dependencies of a tool name its projects with the version of the package, and their assemblies with the version that it gives them by default, which differ from release to release.
        // Only those of the projects with the version of the package are replaced, so a package that the tool depends on keeps its version, even one that is the same.
        if (!NuGetVersion.TryParse(version, out var packageVersion))
        {
            return null;
        }

        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(text) is not System.Text.Json.Nodes.JsonObject root || root["libraries"] is not System.Text.Json.Nodes.JsonObject libraries)
            {
                return null;
            }

            var projectSuffix = "/" + version;
            var projects = libraries
                .Where(x => x.Key.EndsWith(projectSuffix, StringComparison.Ordinal) && x.Value is System.Text.Json.Nodes.JsonObject library && (string?)library["type"] == "project")
                .Select(x => x.Key[..^projectSuffix.Length])
                .ToHashSet(StringComparer.Ordinal);
            if (projects.Count == 0)
            {
                return null;
            }

            var assemblyVersions = new[] { packageVersion.Version.ToString(3), packageVersion.Version.ToString(4) };
            RenameProjects(libraries, projects, projectSuffix);
            if (root["targets"] is System.Text.Json.Nodes.JsonObject targets)
            {
                foreach (var target in targets.Select(x => x.Value).OfType<System.Text.Json.Nodes.JsonObject>())
                {
                    foreach (var (key, value) in target.ToList())
                    {
                        if (value is not System.Text.Json.Nodes.JsonObject entry)
                        {
                            continue;
                        }

                        if (entry["dependencies"] is System.Text.Json.Nodes.JsonObject dependencies)
                        {
                            foreach (var name in dependencies.Select(x => x.Key).Where(x => projects.Contains(x) && (string?)dependencies[x] == version).ToList())
                            {
                                dependencies[name] = VersionPlaceholder;
                            }
                        }

                        if (key.EndsWith(projectSuffix, StringComparison.Ordinal) && projects.Contains(key[..^projectSuffix.Length]) && entry["runtime"] is System.Text.Json.Nodes.JsonObject runtime)
                        {
                            foreach (var assembly in runtime.Select(x => x.Value).OfType<System.Text.Json.Nodes.JsonObject>())
                            {
                                foreach (var property in new[] { "assemblyVersion", "fileVersion" }.Where(x => assemblyVersions.Contains((string?)assembly[x])))
                                {
                                    assembly[property] = VersionPlaceholder;
                                }
                            }
                        }
                    }

                    RenameProjects(target, projects, projectSuffix);
                }
            }

            return root.ToJsonString();
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static void RenameProjects(System.Text.Json.Nodes.JsonObject entries, HashSet<string> projects, string projectSuffix)
    {
        foreach (var key in entries.Select(x => x.Key).Where(x => x.EndsWith(projectSuffix, StringComparison.Ordinal) && projects.Contains(x[..^projectSuffix.Length])).ToList())
        {
            var value = entries[key];
            entries.Remove(key);
            entries[key[..^projectSuffix.Length] + "/" + VersionPlaceholder] = value;
        }
    }

    private static string? SortDocumentation(string text)
    {
        // A documentation file is a doc element with the assembly and the members, which the compiler may write in another order for the same code.
        try
        {
            var document = XDocument.Parse(text);
            if (document.Root is not { Name.LocalName: "doc" } root || root.Elements().FirstOrDefault(x => x.Name.LocalName == "members") is not { } members)
            {
                return null;
            }

            var sortedMembers = members.Elements().OrderBy(x => x.Attribute("name")?.Value, StringComparer.Ordinal).ThenBy(x => x.ToString(SaveOptions.DisableFormatting), StringComparer.Ordinal).ToList();
            members.ReplaceNodes(sortedMembers);
            return document.ToString(SaveOptions.DisableFormatting);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static ValueArray<PackageDebugInformation> ReadDebugInformation(List<(string Path, byte[] Content)> entries, List<(string Path, byte[] Content)> symbolEntries)
    {
        // The assemblies that a package runs with are those of lib, which the reference assemblies of ref, if there are any, were compiled with, and those of a tool in tools.
        var symbols = entries.Concat(symbolEntries).Where(x => x.Path.EndsWith(SymbolsExtension, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Content, StringComparer.OrdinalIgnoreCase);
        var debugInformation = new List<PackageDebugInformation>();
        var toolEntryPoints = GetToolEntryPoints(entries);
        foreach (var (entryPath, content) in entries.OrderBy(x => x.Path, StringComparer.Ordinal))
        {
            var isTool = false;
            if (GetFramework(entryPath, LibraryFolder) is not { } framework)
            {
                if (GetToolFramework(entryPath) is not { } toolFramework)
                {
                    continue;
                }

                framework = toolFramework;
                isTool = true;
            }

            if (!(entryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || (isTool && entryPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) || !IsAssembly(content))
            {
                continue;
            }

            var hasSymbols = symbols.TryGetValue(Path.ChangeExtension(entryPath, SymbolsExtension), out var symbolsContent);
            var information = hasSymbols ? DebugInformation.Read(new MemoryStream(symbolsContent!)) : DebugInformation.ReadEmbedded(ImmutableArray.Create(content));
            if (!information.Documents.IsEmpty)
            {
                var inputs = hasSymbols ? CompilationInputs.Read(new MemoryStream(symbolsContent!)) : CompilationInputs.ReadEmbedded(ImmutableArray.Create(content));
                debugInformation.Add(new PackageDebugInformation(entryPath, framework, information) { CompilationInputs = inputs, IsTool = isTool, IsToolEntryPoint = isTool && (toolEntryPoints == null || IsEntryPoint(entryPath, toolEntryPoints)) });
            }
        }

        // A command can run an executable whose assembly has another name, so when what the commands of a folder of the tool run is not in the folder, each of its assemblies is taken to be one.
        // One that is there, but without debug information, is not one of these assemblies, which the tool then brings along.
        return debugInformation
            .GroupBy(x => x.IsTool ? x.AssemblyPath[..(x.AssemblyPath.LastIndexOf('/') + 1)] : string.Empty)
            .SelectMany(x => x.Key.Length > 0 && toolEntryPoints != null && !entries.Any(entry => entry.Path.StartsWith(x.Key, StringComparison.OrdinalIgnoreCase) && entry.Path.IndexOf('/', x.Key.Length) < 0 && IsEntryPoint(entry.Path, toolEntryPoints))
                ? x.Select(information => information with { IsToolEntryPoint = true })
                : x)
            .OrderBy(x => x.AssemblyPath, StringComparer.Ordinal)
            .ToValueArray();
    }

    private static bool IsEntryPoint(string entryPath, HashSet<string> toolEntryPoints)
    {
        return toolEntryPoints.Contains(entryPath) || toolEntryPoints.Contains(entryPath[..^Path.GetExtension(entryPath).Length]);
    }

    private static HashSet<string>? GetToolEntryPoints(List<(string Path, byte[] Content)> entries)
    {
        // The settings of a tool name the assembly that each of its commands runs, in the folder of the settings. Without settings, every assembly of the tool is taken to be one.
        var settings = entries.Where(x => GetToolFramework(x.Path) != null && string.Equals(Path.GetFileName(x.Path), ToolSettingsFile, StringComparison.OrdinalIgnoreCase)).ToList();
        if (settings.Count == 0)
        {
            return null;
        }

        var entryPoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (settingsPath, content) in settings)
        {
            try
            {
                using var stream = new MemoryStream(content);
                var folder = settingsPath[..(settingsPath.LastIndexOf('/') + 1)];
                foreach (var entryPoint in XDocument.Load(stream).Descendants().Where(x => x.Name.LocalName == "Command").Select(x => x.Attribute("EntryPoint")?.Value).OfType<string>())
                {
                    // An executable, such as the apphost of the tool, is matched with the assembly of its name.
                    var path = folder + entryPoint.Replace('\\', '/');
                    entryPoints.Add(path);
                    entryPoints.Add(path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path);
                }
            }
            catch (XmlException)
            {
                return null;
            }
        }

        return entryPoints;
    }

    private static NuGetFramework? GetFramework(string entryPath, string folder)
    {
        // Only the assemblies directly in the folder of a framework are compiled against. Those in folders below it are resources for cultures.
        if (!entryPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var parts = entryPath[folder.Length..].Split('/');
        if (parts.Length != 2)
        {
            return null;
        }

        var framework = NuGetFramework.ParseFolder(parts[0]);
        return framework.IsUnsupported ? null : framework;
    }

    private static NuGetFramework? GetToolFramework(string entryPath)
    {
        // A tool runs with the assemblies in the folder of its runtime below its framework, such as tools/net10.0/any.
        if (!entryPath.StartsWith(ToolsFolder, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var parts = entryPath[ToolsFolder.Length..].Split('/');
        if (parts.Length != 3)
        {
            return null;
        }

        var framework = NuGetFramework.ParseFolder(parts[0]);
        return framework.IsUnsupported ? null : framework;
    }

    private static bool IsCompileOrRuntimeFile(string entryPath)
    {
        return (entryPath.StartsWith(LibraryFolder, StringComparison.OrdinalIgnoreCase) || entryPath.StartsWith(ReferenceFolder, StringComparison.OrdinalIgnoreCase) || entryPath.StartsWith("runtimes/", StringComparison.OrdinalIgnoreCase))
            && CompileOrRuntimeExtensions.Any(x => entryPath.EndsWith(x, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAssembly(byte[] content)
    {
        try
        {
            using var peReader = new PEReader(ImmutableArray.Create(content));
            return peReader.HasMetadata && peReader.GetMetadataReader().IsAssembly;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    private static XElement? GetElement(XElement? element, string name)
    {
        return element?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    }

    private static ValueArray<PackageDependencyGroup> ReadDependencyGroups(XElement metadata)
    {
        var groups = new Dictionary<NuGetFramework, List<PackageDependency>>();
        void Add(string? targetFramework, PackageDependency dependency)
        {
            var framework = string.IsNullOrWhiteSpace(targetFramework) ? NuGetFramework.AnyFramework : NuGetFramework.Parse(targetFramework);
            (groups.TryGetValue(framework, out var list) ? list : groups[framework] = []).Add(dependency);
        }

        void AddGroup(string? targetFramework)
        {
            var framework = string.IsNullOrWhiteSpace(targetFramework) ? NuGetFramework.AnyFramework : NuGetFramework.Parse(targetFramework);
            groups.TryAdd(framework, []);
        }

        foreach (var element in GetElement(metadata, "dependencies")?.Elements() ?? [])
        {
            if (element.Name.LocalName == "group")
            {
                var targetFramework = element.Attribute("targetFramework")?.Value;
                AddGroup(targetFramework);
                foreach (var dependency in element.Elements().Where(x => x.Name.LocalName == "dependency"))
                {
                    Add(targetFramework, ReadDependency(dependency));
                }
            }
            else if (element.Name.LocalName == "dependency")
            {
                Add(null, ReadDependency(element));
            }
        }

        foreach (var group in GetElement(metadata, "frameworkReferences")?.Elements().Where(x => x.Name.LocalName == "group") ?? [])
        {
            var targetFramework = group.Attribute("targetFramework")?.Value;
            foreach (var frameworkReference in group.Elements().Where(x => x.Name.LocalName == "frameworkReference"))
            {
                Add(targetFramework, new PackageDependency(frameworkReference.Attribute("name")?.Value ?? string.Empty, null, PackageDependencyKind.FrameworkReference));
            }
        }

        return groups
            .Select(x => new PackageDependencyGroup(x.Key, x.Value.OrderBy(dependency => dependency.Id, StringComparer.OrdinalIgnoreCase).ThenBy(dependency => dependency.Kind).ToValueArray()))
            .OrderBy(x => x.Framework.GetShortFolderName(), StringComparer.Ordinal)
            .ToValueArray();
    }

    private static PackageDependency ReadDependency(XElement dependency)
    {
        var id = dependency.Attribute("id")?.Value ?? string.Empty;
        var versionRange = VersionRange.TryParse(dependency.Attribute("version")?.Value ?? string.Empty, out var range) ? range : VersionRange.All;
        var include = dependency.Attribute("include")?.Value;
        var exclude = dependency.Attribute("exclude")?.Value;

        // Code that references the package compiles against the dependency unless its compile assets are excluded.
        var isBuildOnly = (exclude != null && Split(exclude).Any(x => CompileAll.Contains(x, StringComparer.OrdinalIgnoreCase)))
            || (include != null && !Split(include).Any(x => CompileAll.Contains(x, StringComparer.OrdinalIgnoreCase)));
        return new PackageDependency(id, versionRange, isBuildOnly ? PackageDependencyKind.BuildOnly : PackageDependencyKind.Package);
    }

    private static string[] Split(string assets)
    {
        return assets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static ValueArray<PackageMetadataValue> ReadMetadata(XElement metadata)
    {
        return metadata.Elements()
            .Where(x => !SeparateMetadata.Contains(x.Name.LocalName))
            .Select(x => new PackageMetadataValue(x.Name.LocalName, Describe(x)))
            .GroupBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => new PackageMetadataValue(x.Key, string.Join(Environment.NewLine, x.Select(value => value.Value))))
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ToValueArray();
    }

    private static string Describe(XElement element)
    {
        // The namespace of a manifest depends on the version of NuGet that packed it, and the commit of the repository differs in every build.
        var attributes = element.Attributes()
            .Where(x => !x.IsNamespaceDeclaration && !(element.Name.LocalName == "repository" && x.Name.LocalName == "commit"))
            .Select(x => $"{x.Name.LocalName}=\"{x.Value}\"");
        var content = element.HasElements ? string.Join(" ", element.Elements().Select(x => $"<{string.Join(" ", new[] { x.Name.LocalName, Describe(x) }.Where(part => part.Length > 0))}>")) : element.Value.Trim();
        return string.Join(" ", attributes.Append(content).Where(x => x.Length > 0));
    }
}
