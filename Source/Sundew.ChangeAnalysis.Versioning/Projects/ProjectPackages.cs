// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectPackages.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using NuGet.Frameworks;
using NuGet.Versioning;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Makes the packages that evaluated projects would be packed into, as far as a package can be known before a build: its frameworks without assemblies, its dependencies as NuGet would write them,
/// the files that it packs, its metadata as its manifest would have it, and its source files with the preprocessor symbols of each framework in place of the debug information of a build.
/// Such a package compares with another one made the same way like a package of a build does, except for the public API, which takes the assemblies: <see cref="DesignTime.PredictedApi"/> gives it those that are compiled from its projects.
/// </summary>
public static class ProjectPackages
{
    private const string LibraryFolder = "lib/";
    private const string ToolsFolder = "tools/";
    private const string AnalyzersFolder = "analyzers/";
    private const string ContentFolder = "content/";
    private const string ContentFilesFolder = "contentFiles/any/";
    private const string ToolPackageType = "DotnetTool";
    private const char ListSeparator = ';';
    private const string SupportedPlatformVersionItemType = "SdkSupportedTargetPlatformVersion";
    private static readonly string[] MSBuildFolders = ["build/", "buildTransitive/", "buildMultiTargeting/"];
    private static readonly string[] MSBuildExtensions = [".props", ".targets"];
    private static readonly string[] ReleaseSymbols = ["RELEASE", "TRACE"];
    private static readonly string[] DefaultPrivateAssets = ["contentfiles", "analyzers", "build"];
    private static readonly string[] AllAssets = ["compile", "runtime", "contentfiles", "build", "buildtransitive", "native", "analyzers"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Makes the packages of the given projects that are packed.
    /// </summary>
    /// <param name="projects">The evaluated projects, with those they reference, see <see cref="ProjectEvaluator"/>.</param>
    /// <param name="getVersion">Gets the version that a package of a project is given, which a reference to the project depends on as well.</param>
    /// <returns>The packages, ordered by id.</returns>
    public static ValueArray<Package> Create(IReadOnlyList<EvaluatedProject> projects, Func<EvaluatedProject, NuGetVersion> getVersion)
    {
        return Create(projects, getVersion, _ => false);
    }

    /// <summary>
    /// Makes the packages of the given projects that are packed, where several projects may pack one package id, such as a .NET tool with a project for each version of .NET.
    /// Such a package is that of one of its projects, with the source files of all of them, so that a change of any of them is a change of the package.
    /// </summary>
    /// <param name="projects">The evaluated projects, with those they reference, see <see cref="ProjectEvaluator"/>.</param>
    /// <param name="getVersion">Gets the version that a package of a project is given, which a reference to the project depends on as well.</param>
    /// <param name="isPreferred">Tells the project whose package is taken when several projects pack its id. It is the first one of them when it tells none.</param>
    /// <returns>The packages, ordered by id.</returns>
    public static ValueArray<Package> Create(IReadOnlyList<EvaluatedProject> projects, Func<EvaluatedProject, NuGetVersion> getVersion, Func<EvaluatedProject, bool> isPreferred)
    {
        var byPath = projects.GroupBy(x => x.ProjectFilePath, PathComparer).ToDictionary(x => x.Key, x => x.First(), PathComparer);
        return projects
            .Where(x => x.IsGiven && x.IsPackable)
            .GroupBy(x => x.PackageId, StringComparer.OrdinalIgnoreCase)
            .Select(x => Create(x.OrderByDescending(isPreferred).ToList(), byPath, getVersion))
            .OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ToValueArray();
    }

    /// <summary>
    /// Gets the preprocessor symbols that a build of a framework of a project parses its source files with: those that the project defines, those of the framework that the SDK adds, and those of a Release build.
    /// </summary>
    /// <param name="framework">The evaluated framework of the project.</param>
    /// <returns>The symbols.</returns>
    public static ValueArray<string> GetPreprocessorSymbols(EvaluatedFramework framework)
    {
        // The SDK normalizes a supported version of a platform that has one, such as 10.0.19041.1 to 10.0.19041.0, and defines a symbol for it instead.
        var defined = (framework.GetProperty("DefineConstants") ?? string.Empty).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var frameworkSymbols = framework.IsTrue("DisableImplicitFrameworkDefines")
            ? ValueArray<string>.Empty
            : FrameworkSymbols.Get(
                framework.Framework,
                framework.GetProperty("EffectiveTargetPlatformVersion") ?? framework.GetProperty("TargetPlatformVersion"),
                framework.Items.ContainsKey(SupportedPlatformVersionItemType) ? framework.GetItems(SupportedPlatformVersionItemType).Select(x => x.GetMetadata("NormalizedSupportedTargetPlatformVersion") ?? x.Identity) : null);
        return defined.Concat(frameworkSymbols).Concat(ReleaseSymbols).Distinct(StringComparer.Ordinal).ToValueArray();
    }

    private static Package Create(IReadOnlyList<EvaluatedProject> projects, Dictionary<string, EvaluatedProject> projectsByPath, Func<EvaluatedProject, NuGetVersion> getVersion)
    {
        var package = Create(projects[0], projectsByPath, getVersion);
        return projects.Count == 1
            ? package
            : package with { DebugInformation = projects.SelectMany(x => GetDebugInformation(x, projectsByPath, HasDocumentationFile(x))).OrderBy(x => x.AssemblyPath, StringComparer.Ordinal).ToValueArray() };
    }

    private static Package Create(EvaluatedProject project, Dictionary<string, EvaluatedProject> projects, Func<EvaluatedProject, NuGetVersion> getVersion)
    {
        var version = getVersion(project);
        var isTool = project.IsTool;
        var frameworks = project.Frameworks;
        var includesBuildOutput = !string.Equals(project.GetProperty("IncludeBuildOutput"), bool.FalseString, StringComparison.OrdinalIgnoreCase);
        var hasDocumentationFile = HasDocumentationFile(project);

        // NuGet prunes the packages of a framework when the project says so, and otherwise for all of its frameworks when one of them is .NET 10 or later, which is what the SDK tells by default.
        var prunesByDefault = frameworks.Any(x => x.IsTrue("RestorePackagePruningDefault"));

        // A .NET tool has its assemblies in tools/, and neither frameworks that code compiles against nor dependencies.
        var packageFrameworks = isTool || !includesBuildOutput ? ValueArray<PackageFramework>.Empty : frameworks.Select(x => new PackageFramework(x.Framework, ValueArray<PackageAssembly>.Empty)).OrderBy(x => x.Name, StringComparer.Ordinal).ToValueArray();
        var dependencyGroups = isTool || project.IsTrue("SuppressDependenciesWhenPacking")
            ? ValueArray<PackageDependencyGroup>.Empty
            : frameworks
                .Select(x => new PackageDependencyGroup(x.Framework, GetDependencies(x, x.GetProperty("RestoreEnablePackagePruning") != null ? x.IsTrue("RestoreEnablePackagePruning") : prunesByDefault, projects, getVersion)))
                .OrderBy(x => x.Framework.GetShortFolderName(), StringComparer.Ordinal)
                .ToValueArray();
        var files = GetFiles(project, hasDocumentationFile && includesBuildOutput && !isTool);
        var otherContracts = isTool ? OtherContracts.CommandLine : OtherContracts.None;
        if (files.Any(x => MSBuildFolders.Any(folder => x.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) && MSBuildExtensions.Any(extension => x.Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))))
        {
            otherContracts |= OtherContracts.MSBuild;
        }

        if (files.Any(x => x.Path.StartsWith(AnalyzersFolder, StringComparison.OrdinalIgnoreCase)))
        {
            otherContracts |= OtherContracts.Analyzers;
        }

        return new Package(project.PackageId, version, null, packageFrameworks, dependencyGroups, GetMetadata(project), files, otherContracts, project.ProjectFilePath)
        {
            DebugInformation = GetDebugInformation(project, projects, hasDocumentationFile),
            IsFromProject = true,

            // A package without assemblies that code compiles against, such as a .NET tool or one that only brings others, has the public API of its package from a build, which has none, without compiling.
            Api = packageFrameworks.Count == 0 ? new PackageApi.Predicted() : new PackageApi.NotCompiled(),
        };
    }

    private static bool HasDocumentationFile(EvaluatedProject project)
    {
        return project.IsTrue("GenerateDocumentationFile") || project.GetProperty("DocumentationFile") != null;
    }

    private static ValueArray<PackageDependency> GetDependencies(EvaluatedFramework framework, bool prunes, Dictionary<string, EvaluatedProject> projects, Func<EvaluatedProject, NuGetVersion> getVersion)
    {
        // A package that the framework prunes, up to the version that it has, is not a dependency of the package, such as a package that is part of the framework.
        var prunedVersions = prunes
            ? framework.GetItems(ProjectEvaluator.PruningItem)
                .Select(x => (x.Identity, Version: NuGetVersion.TryParse(x.GetMetadata("Version") ?? string.Empty, out var version) ? version : null))
                .Where(x => x.Version != null)
                .GroupBy(x => x.Identity, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Max(item => item.Version)!, StringComparer.OrdinalIgnoreCase)
            : [];

        // The versions of Central Package Management are those of the PackageVersion items, unless a reference overrides it.
        var centralVersions = framework.GetItems("PackageVersion").GroupBy(x => x.Identity, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Last().GetMetadata("Version"), StringComparer.OrdinalIgnoreCase);
        var dependencies = new List<PackageDependency>();
        foreach (var reference in framework.GetItems("PackageReference"))
        {
            if (GetIncludedAssets(reference) is not { Count: > 0 } includedAssets)
            {
                continue;
            }

            var versions = reference.GetMetadata("VersionOverride") ?? reference.GetMetadata("Version") ?? centralVersions.GetValueOrDefault(reference.Identity);
            var versionRange = VersionRange.TryParse(versions ?? string.Empty, out var range) ? range : VersionRange.All;
            if (versionRange.MinVersion is { } minimumVersion && prunedVersions.TryGetValue(reference.Identity, out var prunedVersion) && minimumVersion <= prunedVersion)
            {
                continue;
            }

            dependencies.Add(new PackageDependency(reference.Identity, versionRange, includedAssets.Contains("compile") ? PackageDependencyKind.Package : PackageDependencyKind.BuildOnly));
        }

        // A reference to a project that is packed is a dependency on its package, from the version that the packages share.
        foreach (var reference in framework.GetItems("ProjectReference").Where(x => !x.IsFalse("ReferenceOutputAssembly")))
        {
            if (!projects.TryGetValue(reference.FullPath, out var referencedProject) || !referencedProject.IsPackable || GetIncludedAssets(reference) is not { Count: > 0 } includedAssets)
            {
                continue;
            }

            var referencedVersion = getVersion(referencedProject).ToNormalizedString();
            dependencies.Add(new PackageDependency(referencedProject.PackageId, VersionRange.Parse(referencedVersion), includedAssets.Contains("compile") ? PackageDependencyKind.Package : PackageDependencyKind.BuildOnly));
        }

        // The shared frameworks that the project references besides the one that its SDK implies.
        dependencies.AddRange(framework.GetItems("FrameworkReference").Where(x => !x.IsTrue("IsImplicitlyDefined")).Select(x => new PackageDependency(x.Identity, null, PackageDependencyKind.FrameworkReference)));
        return dependencies
            .GroupBy(x => (x.Kind == PackageDependencyKind.FrameworkReference, x.Id.ToLowerInvariant()))
            .Select(x => x.Last())
            .OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Kind)
            .ToValueArray();
    }

    private static HashSet<string>? GetIncludedAssets(EvaluatedItem reference)
    {
        // NuGet writes the assets of a dependency that consumers get: those that it includes, less those that it excludes, less its private ones, and none at all when all of them are private.
        var privateAssets = Split(reference.GetMetadata("PrivateAssets")) ?? DefaultPrivateAssets;
        if (privateAssets.Contains("all"))
        {
            return null;
        }

        var includedAssets = Expand(Split(reference.GetMetadata("IncludeAssets")) ?? ["all"]);
        includedAssets.ExceptWith(Expand(Split(reference.GetMetadata("ExcludeAssets")) ?? []));
        includedAssets.ExceptWith(Expand(privateAssets));
        return includedAssets;
    }

    private static string[]? Split(string? assets)
    {
        return assets?.Split([ListSeparator, ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.ToLowerInvariant()).ToArray();
    }

    private static HashSet<string> Expand(IEnumerable<string> assets)
    {
        var expanded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in assets)
        {
            if (asset == "all")
            {
                expanded.UnionWith(AllAssets);
            }
            else if (asset != "none")
            {
                expanded.Add(asset);
            }
        }

        return expanded;
    }

    private static ValueArray<PackedFile> GetFiles(EvaluatedProject project, bool hasDocumentationFile)
    {
        // The files that the project packs, by their paths in the package. A file that the build writes, such as one of its output, is not there before the build, so its content is not known.
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var projectDirectory = Path.GetDirectoryName(project.ProjectFilePath)!;
        foreach (var framework in project.Frameworks)
        {
            var targetFramework = framework.Framework.GetShortFolderName();
            foreach (var item in new[] { "None", "Content", "Compile" }.SelectMany(type => framework.GetItems(type).Select(item => (Type: type, Item: item))).Where(x => x.Type == "Content" ? !x.Item.IsFalse("Pack") : x.Item.IsTrue("Pack")).Select(x => x.Item))
            {
                foreach (var packagePath in GetPackagePaths(item, projectDirectory, targetFramework))
                {
                    files[packagePath] = GetHash(packagePath, item.FullPath);
                }
            }

            // The documentation file that the build writes, whose content changes with the documentation comments of the sources.
            if (hasDocumentationFile)
            {
                files[$"{LibraryFolder}{targetFramework}/{project.AssemblyName}.xml"] = string.Empty;
            }
        }

        return files.Select(x => new PackedFile(x.Key, x.Value)).OrderBy(x => x.Path, StringComparer.Ordinal).ToValueArray();
    }

    private static IEnumerable<string> GetPackagePaths(EvaluatedItem item, string projectDirectory, string targetFramework)
    {
        // A file goes where its PackagePath says: a folder, when it ends with a separator or has another extension than the file, or else the path of the file in the package.
        // Without one it goes to content/ and contentFiles/, by its path in the project.
        var fileName = Path.GetFileName(item.FullPath);
        var relativePath = (item.GetMetadata("Link") ?? (Path.IsPathRooted(item.Identity) ? Path.GetRelativePath(projectDirectory, item.Identity) : item.Identity)).Replace('\\', '/').TrimStart('/');
        if (item.GetMetadata("PackagePath") is not { } packagePaths)
        {
            yield return ContentFolder + relativePath;
            yield return $"{ContentFilesFolder}{targetFramework}/{relativePath}";
            yield break;
        }

        foreach (var packagePath in packagePaths.Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var path = packagePath.Replace('\\', '/').TrimStart('/');
            var isFolder = path.Length == 0 || path.EndsWith('/') || !string.Equals(Path.GetExtension(path), Path.GetExtension(fileName), StringComparison.OrdinalIgnoreCase);
            var recursiveDirectory = (item.GetMetadata("RecursiveDir") ?? string.Empty).Replace('\\', '/');
            yield return isFolder ? $"{(path.Length == 0 ? string.Empty : path.TrimEnd('/') + "/")}{recursiveDirectory}{fileName}" : path;
        }
    }

    private static string GetHash(string packagePath, string filePath)
    {
        // A file is hashed as a packed file is, so that what normalizes the files of packages normalizes it as well. A file that is not there yet has no hash.
        try
        {
            return File.Exists(filePath) ? PackageReader.GetHash(packagePath, File.ReadAllBytes(filePath), string.Empty) : string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static ValueArray<PackageMetadataValue> GetMetadata(EvaluatedProject project)
    {
        // The elements of the manifest that NuGet writes from the properties, as PackageReader reads them: the text of an element, after its attributes.
        var metadata = new List<PackageMetadataValue>();
        void Add(string name, string? value)
        {
            if (value != null)
            {
                metadata.Add(new PackageMetadataValue(name, value));
            }
        }

        Add("title", project.GetProperty("Title"));
        Add("authors", project.GetProperty("Authors"));
        Add("requireLicenseAcceptance", project.IsTrue("PackageRequireLicenseAcceptance") ? "true" : null);
        Add("developmentDependency", project.IsTrue("DevelopmentDependency") ? "true" : null);
        if (project.GetProperty("PackageLicenseExpression") is { } licenseExpression)
        {
            Add("license", $"type=\"expression\" {licenseExpression}");
            Add("licenseUrl", $"https://licenses.nuget.org/{licenseExpression}");
        }
        else if (project.GetProperty("PackageLicenseFile") is { } licenseFile)
        {
            Add("license", $"type=\"file\" {licenseFile}");
            Add("licenseUrl", "https://aka.ms/deprecateLicenseUrl");
        }
        else
        {
            Add("licenseUrl", project.GetProperty("PackageLicenseUrl"));
        }

        Add("icon", project.GetProperty("PackageIcon"));
        Add("readme", project.GetProperty("PackageReadmeFile"));
        Add("projectUrl", project.GetProperty("PackageProjectUrl"));
        Add("description", project.GetProperty("Description"));
        Add("releaseNotes", project.GetProperty("PackageReleaseNotes"));
        Add("copyright", project.GetProperty("Copyright"));
        Add("tags", project.GetProperty("PackageTags") is { } tags ? string.Join(" ", tags.Split([ListSeparator, ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : null);
        Add("serviceable", project.IsTrue("Serviceable") ? "true" : null);
        var repository = new[] { ("type", project.GetProperty("RepositoryType")), ("url", project.GetProperty("RepositoryUrl")), ("branch", project.GetProperty("RepositoryBranch")) }.Where(x => x.Item2 != null).Select(x => $"{x.Item1}=\"{x.Item2}\"").ToList();
        Add("repository", repository.Count == 0 ? null : string.Join(" ", repository));
        Add("packageTypes", project.IsTool ? $"<packageType name=\"{ToolPackageType}\">" : null);
        return metadata.OrderBy(x => x.Name, StringComparer.Ordinal).ToValueArray();
    }

    private static ValueArray<PackageDebugInformation> GetDebugInformation(EvaluatedProject project, Dictionary<string, EvaluatedProject> projects, bool hasDocumentationFile)
    {
        // The source files that each framework compiles take the place of the debug information that a build writes. A .NET tool brings along the projects it references, whose sources it runs as well.
        var debugInformation = new List<PackageDebugInformation>();
        foreach (var framework in project.Frameworks)
        {
            var targetFramework = framework.Framework.GetShortFolderName();
            var folder = project.IsTool ? $"{ToolsFolder}{targetFramework}/any/" : $"{LibraryFolder}{targetFramework}/";
            debugInformation.Add(Create(project, framework, folder, framework.Framework) with { IsTool = project.IsTool, IsToolEntryPoint = project.IsTool, HasDocumentationFile = hasDocumentationFile && !project.IsTool });
            if (!project.IsTool)
            {
                continue;
            }

            foreach (var referencedProject in GetBroughtAlong(project, framework, projects))
            {
                // The referenced project is built for the framework of its own that is nearest to that of the tool.
                var nearest = NuGetFrameworkUtility.GetNearest(referencedProject.Frameworks, framework.Framework, x => x.Framework);
                if (nearest != null)
                {
                    debugInformation.Add(Create(referencedProject, nearest, folder, framework.Framework) with { IsTool = true });
                }
            }
        }

        return debugInformation.OrderBy(x => x.AssemblyPath, StringComparer.Ordinal).ToValueArray();
    }

    private static PackageDebugInformation Create(EvaluatedProject project, EvaluatedFramework framework, string folder, NuGetFramework packageFramework)
    {
        var documents = framework.GetItems("Compile").Select(x => x.FullPath).Distinct(PathComparer).ToImmutableArray();
        var symbols = GetPreprocessorSymbols(framework);
        var languageVersion = framework.GetProperty("LangVersion");
        var options = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        options["define"] = string.Join(",", symbols);
        if (languageVersion != null)
        {
            options["language-version"] = languageVersion;
        }

        if (framework.GetProperty("Nullable") is { } nullable)
        {
            options["nullable"] = nullable;
        }

        var debugInformation = new DebugInformation(documents, ImmutableDictionary<string, string>.Empty, languageVersion, symbols.ToImmutableArray());
        return new PackageDebugInformation($"{folder}{project.AssemblyName}.dll", packageFramework, debugInformation)
        {
            CompilationInputs = new CompilationInputs(documents, ImmutableDictionary<string, string>.Empty, options.ToImmutable(), []),
            ProjectFilePath = project.ProjectFilePath,
        };
    }

    private static List<EvaluatedProject> GetBroughtAlong(EvaluatedProject tool, EvaluatedFramework framework, Dictionary<string, EvaluatedProject> projects)
    {
        // The projects that the tool references, and those that they reference in turn, each once.
        var found = new List<EvaluatedProject>();
        var visited = new HashSet<string>(PathComparer) { tool.ProjectFilePath };
        var queue = new Queue<EvaluatedFramework>([framework]);
        while (queue.TryDequeue(out var current))
        {
            foreach (var reference in current.GetItems("ProjectReference").Where(x => !x.IsFalse("ReferenceOutputAssembly")))
            {
                if (!visited.Add(reference.FullPath) || !projects.TryGetValue(reference.FullPath, out var referencedProject))
                {
                    continue;
                }

                found.Add(referencedProject);
                if (NuGetFrameworkUtility.GetNearest(referencedProject.Frameworks, framework.Framework, x => x.Framework) is { } nearest)
                {
                    queue.Enqueue(nearest);
                }
            }
        }

        return found;
    }
}
