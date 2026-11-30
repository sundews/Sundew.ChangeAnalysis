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
    private const string AnalyzersFolder = "analyzers/";
    private const string EmptyFolderFile = "_._";
    private const string ToolPackageType = "DotnetTool";
    private static readonly string[] MSBuildFolders = ["build/", "buildTransitive/", "buildMultiTargeting/"];
    private static readonly string[] MSBuildExtensions = [".props", ".targets"];
    private static readonly string[] CompileOrRuntimeExtensions = [".dll", ".exe", ".winmd", ".pdb"];
    private static readonly string[] CompileAll = ["Compile", "All"];

    // The parts of a manifest that are compared on their own, or that differ in every build like the commit of the repository.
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

            files.Add(new PackedFile(entryPath, Convert.ToHexString(SHA256.HashData(content))));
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
            path) { DebugInformation = ReadDebugInformation(entries, symbolEntries) });
    }

    private static ValueArray<PackageDebugInformation> ReadDebugInformation(List<(string Path, byte[] Content)> entries, List<(string Path, byte[] Content)> symbolEntries)
    {
        // The assemblies that a package runs with are those of lib, which the reference assemblies of ref, if there are any, were compiled with.
        var symbols = entries.Concat(symbolEntries).Where(x => x.Path.EndsWith(SymbolsExtension, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Content, StringComparer.OrdinalIgnoreCase);
        var debugInformation = new List<PackageDebugInformation>();
        foreach (var (entryPath, content) in entries.OrderBy(x => x.Path, StringComparer.Ordinal))
        {
            if (GetFramework(entryPath, LibraryFolder) is not { } framework || !entryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !IsAssembly(content))
            {
                continue;
            }

            var hasSymbols = symbols.TryGetValue(Path.ChangeExtension(entryPath, SymbolsExtension), out var symbolsContent);
            var information = hasSymbols ? DebugInformation.Read(new MemoryStream(symbolsContent!)) : DebugInformation.ReadEmbedded(ImmutableArray.Create(content));
            if (!information.Documents.IsEmpty)
            {
                var inputs = hasSymbols ? CompilationInputs.Read(new MemoryStream(symbolsContent!)) : CompilationInputs.ReadEmbedded(ImmutableArray.Create(content));
                debugInformation.Add(new PackageDebugInformation(entryPath, framework, information) { CompilationInputs = inputs });
            }
        }

        return debugInformation.ToValueArray();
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
