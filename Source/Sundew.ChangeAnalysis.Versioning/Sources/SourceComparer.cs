// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Relates the changes of the sources of a repository to the packages that were built from it, and tells what the changes are as long as the public API shows no difference for them.
/// A changed file belongs to the assemblies whose debug information names it, or that the project in its directory builds.
/// A change of a declaration is a patch change, a file whose declarations did not change has no change, and a file that no package ships is no change either.
/// <see cref="Combine"/> adds the changes to the comparison of the packages, which gives the findings of the public API the place of their declaration.
/// </summary>
public static class SourceComparer
{
    private const string SourceFileExtension = ".cs";
    private const string ProjectFilePattern = "*.csproj";
    private const string AnyProjectFilePattern = "*.*proj";
    private const string ProjectExtensionEnd = "proj";
    private const string ResourcesExtension = ".resx";
    private const char PathSeparator = '/';
    private static readonly string[] BuildFileExtensions = [".props", ".targets"];
    private static readonly string[] BuildFileNames = ["Directory.Build.rsp", "global.json"];
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static readonly CSharpParseOptions DefaultParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>
    /// Compares the changes of the sources of the specified packages.
    /// </summary>
    /// <param name="changeSet">The changes of the repository since the base, such as the last release, with the texts of the files before and after.</param>
    /// <param name="packages">The packages that were built from the repository as it is, with their debug information.</param>
    /// <param name="options">The options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes of each package, and the changed files that no package ships.</returns>
    public static SourceComparison Compare(ChangeSet changeSet, IReadOnlyList<Package> packages, SourceComparisonOptions options, CancellationToken cancellationToken = default)
    {
        // Git names files by the directories they are in, and the root that was given, or the paths that a build wrote, can go through links.
        var physicalPath = new PhysicalPath();
        var root = physicalPath.GetDirectory(options.RepositoryPath);
        var sourceRoots = options.SourceRoots ?? [SourceRoot.ForRepository(root)];
        var assemblies = packages.SelectMany(x => GetAssemblies(x, root, sourceRoots, physicalPath)).ToList();
        var changes = packages.ToDictionary(x => x.Id, _ => new List<SourceChange>(), StringComparer.OrdinalIgnoreCase);
        var notes = packages.ToDictionary(x => x.Id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies.Where(x => !x.HasDebugInformation))
        {
            notes[assembly.Package.Id].Add(assembly.ProjectFilePaths.Count == 0
                ? $"{assembly.Package} has no debug information for {assembly.FileName}, and its project file is not found, so a change of its sources that leaves its API as it is is not seen."
                : $"{assembly.Package} has no debug information for {assembly.FileName}, so its source files are taken to be those in the directory of its project, read without the preprocessor symbols of the build.");
        }

        var unshippedFiles = new List<string>();
        var unanalyzedFiles = new List<string>();
        var repositoryNotes = new List<string>();
        var fileChanges = changeSet.FileChanges.Select(x => Resolve(x, physicalPath)).ToList();
        var changedProjectPaths = fileChanges.SelectMany(x => x switch
        {
            RenamedFile renamedFile => new[] { renamedFile.OldPath, renamedFile.Path },
            _ => [x.Path],
        }).Where(IsProjectFile).ToList();
        foreach (var fileChange in fileChanges.OrderBy(x => x.Path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (oldPath, path, oldText, text) = GetTexts(fileChange);
            var paths = new[] { path, oldPath }.OfType<string>().Distinct(PathComparer).ToArray();
            var relativePath = GetRelativePath(root, path ?? oldPath!);
            if (relativePath == null)
            {
                continue;
            }

            if (paths.Any(IsSourceFile))
            {
                var oldRelativePath = oldPath == null ? relativePath : GetRelativePath(root, oldPath) ?? relativePath;
                if (!CompareSourceFile(assemblies, oldPath, path, oldText, text, relativePath, oldRelativePath, changes, notes, options, cancellationToken))
                {
                    unshippedFiles.Add(relativePath);
                }

                continue;
            }

            // A directory whose files an assembly was compiled from changed as a whole, such as a submodule whose commit changed, and what changed in it is not known.
            var directoryOwners = paths.Any(x => !Path.HasExtension(x) || Directory.Exists(x))
                ? assemblies.Where(x => paths.Any(path => x.Documents.Any(document => IsInDirectory(document, path) && !PathComparer.Equals(document, path)) || x.ProjectFilePaths.Any(projectFilePath => IsInDirectory(projectFilePath, path)))).ToList()
                : [];
            if (directoryOwners.Count > 0)
            {
                foreach (var assembly in directoryOwners)
                {
                    changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.UnanalyzedFileChanged, relativePath, "The directory with source files of the assembly changed as a whole, such as a submodule whose commit changed, so what changed in it is not analyzed.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                }

                unanalyzedFiles.Add(relativePath);
                continue;
            }

            var projectOwners = assemblies.Where(x => paths.Any(path => x.ProjectFilePaths.Contains(path, PathComparer))).ToList();
            var (buildFileOwners, isImported) = projectOwners.Count == 0 && paths.Any(IsBuildFile) ? GetBuildFileOwners(assemblies, paths, root, changedProjectPaths) : ([], false);
            if (projectOwners.Count > 0 || buildFileOwners.Count > 0)
            {
                // A project or build file whose elements did not change, because only its comments or whitespace did, changes nothing that MSBuild reads.
                var isProjectFile = projectOwners.Count > 0;
                if (fileChange is ModifiedFile && IsSameXml(oldText, text))
                {
                    foreach (var assembly in isProjectFile ? projectOwners : buildFileOwners)
                    {
                        changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.FormattingChanged, relativePath, $"Only comments or whitespace of the {(isProjectFile ? "project" : "build")} file changed.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                    }

                    continue;
                }

                // What a project or build file changes besides the frameworks, the dependencies and the files of the packages takes reading it as MSBuild does.
                foreach (var assembly in isProjectFile ? projectOwners : buildFileOwners)
                {
                    var message = isProjectFile ? "The project file changed." : isImported ? "A build file that the projects can import changed." : "A build file that the project is built with changed.";
                    changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.BuildFileChanged, relativePath, message, assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                    if (isProjectFile)
                    {
                        notes[assembly.Package.Id].Add($"The project file {relativePath} of {assembly.Package} changed: {DescribeCompared(options, "package")}");
                    }
                }

                // A build file that the projects share is told once.
                if (!isProjectFile)
                {
                    var packageCount = buildFileOwners.Select(x => x.Package).Distinct().Count();
                    var packagesText = packageCount == 1 ? $"{buildFileOwners[0].Package} is" : $"{packageCount} packages are";
                    repositoryNotes.Add(isImported
                        ? $"The build file {relativePath} changed, which is in the directory of no project, so it is taken to be one that the shipped projects import, and {packagesText} taken to be built with it: {DescribeCompared(options, "packages")}"
                        : $"The build file {relativePath} changed, which {packagesText} built with: {DescribeCompared(options, "packages")}");
                }

                continue;
            }

            // A file that a package packs, such as a README of the repository, is one with the content of a packed file. A package is compared with its files when its base is a package,
            // and otherwise the change is one of the package. A file that was deleted is not packed anymore, which only the packages tell.
            var packingPackages = path == null ? [] : GetPackingPackages(packages, path);
            if (packingPackages.Count > 0)
            {
                if (!options.ComparesPackages)
                {
                    foreach (var package in packingPackages)
                    {
                        changes[package.Id].Add(new SourceChange(VersioningRules.PackedFilesChanged, relativePath, $"The file '{relativePath}', which the package packs, changed.", null, [], new SourceLocation(relativePath, 0), null));
                    }
                }

                continue;
            }

            var projectAssemblies = assemblies.Where(x => paths.Any(x.IsInProject)).ToList();
            if (projectAssemblies.Count == 0)
            {
                unshippedFiles.Add(relativePath);
            }
            else if (paths.Any(x => x.EndsWith(ResourcesExtension, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var assembly in projectAssemblies)
                {
                    changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.ResourcesOrUsingsChanged, relativePath, "The resources changed.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                }
            }
            else
            {
                // What another file in the directory of a shipped project changes is not known: the build may read it, or copy it to the output.
                foreach (var assembly in projectAssemblies)
                {
                    changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.UnanalyzedFileChanged, relativePath, "A file in the directory of the project that is neither a C# source nor packed changed, so what it changes is not analyzed.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                }

                unanalyzedFiles.Add(relativePath);
            }
        }

        foreach (var (packageId, packageChanges) in changes)
        {
            PairMovedDeclarations(packageChanges, ComparesApi(options, packageId));
        }

        // The paths of files that the base had, or that came from a file it had: those that were changed, deleted or renamed, on both sides of a rename.
        var addedPaths = fileChanges.Select(x => x is AddedFile addedFile ? addedFile.Path : null).OfType<string>().ToHashSet(PathComparer);
        var basePaths = fileChanges.SelectMany(x => x switch
        {
            ModifiedFile modifiedFile => [modifiedFile.Path],
            DeletedFile deletedFile => [deletedFile.Path],
            RenamedFile renamedFile => new[] { renamedFile.OldPath, renamedFile.Path },
            _ => [],
        }).ToList();
        return new SourceComparison(
            packages.Select(x =>
            {
                // Whether a package is new is told by its own assemblies, not by those that a tool brings along, such as those of a library of the repository that it references.
                var packageAssemblies = assemblies.Where(assembly => assembly.Package == x && !assembly.IsBroughtByTool).ToList();
                return new PackageSourceChanges(
                    x.Id,
                    changes[x.Id].Distinct().ToValueArray(),
                    notes[x.Id].Distinct(StringComparer.Ordinal).ToValueArray(),
                    IsAddedSinceBase(packageAssemblies, root, addedPaths, basePaths))
                {
                    ProjectFilePaths = GetProjectFilePaths(x, packageAssemblies),
                    HasProjectFromBase = packageAssemblies.Any(assembly => IsProjectFromBase(assembly, addedPaths, basePaths)),
                    ToolAssembliesWithSources = assemblies
                        .Where(assembly => assembly.Package == x && assembly.IsTool && assembly.Documents.Any(document => GetRelativePath(root, document) is { } relativePath && !IsOutput(relativePath) && File.Exists(document)))
                        .Select(assembly => Path.GetFileNameWithoutExtension(assembly.FileName))
                        .ToValueArray(),
                };
            }).ToValueArray(),
            unshippedFiles.Distinct(StringComparer.Ordinal).ToValueArray(),
            unanalyzedFiles.Distinct(StringComparer.Ordinal).ToValueArray(),
            repositoryNotes.Distinct(StringComparer.Ordinal).ToValueArray());
    }

    /// <summary>
    /// Adds the changes of the sources of a package to the comparison of the package with its base.
    /// A finding of the public API gets the place of the declaration it is about, and a change of a declaration that a finding is about is not a change of its own.
    /// The other changes follow the findings of the comparison.
    /// </summary>
    /// <param name="comparison">The comparison of the package with its base.</param>
    /// <param name="sourceChanges">The changes of the sources of the package.</param>
    /// <returns>The comparison with the changes of the sources.</returns>
    public static PackageComparison Combine(PackageComparison comparison, PackageSourceChanges sourceChanges)
    {
        var consumed = new HashSet<SourceChange>(ReferenceEqualityComparer.Instance);
        var findings = new List<PackageFinding>();
        foreach (var finding in comparison.Findings)
        {
            if (finding.Assembly == null || !DocumentationId.TryParse(finding.Subject, out var id))
            {
                findings.Add(finding);
                continue;
            }

            if (FindDeclaration(id, finding.Assembly, sourceChanges.Changes, consumed) is not { DeclarationChange: { } declarationChange } match)
            {
                // A member that has no declaration of its own, such as the Invoke method of a delegate, a member of a positional record, or one that a generator writes, is where its type is.
                // A change of the type declaration is what changed a member that the type declaration itself declares.
                var type = sourceChanges.Changes.FirstOrDefault(x => string.Equals(x.Assembly, finding.Assembly, StringComparison.OrdinalIgnoreCase) && x.DeclarationChange is { } change && id.IsMemberOf(change.Declaration));
                findings.Add(type == null ? finding : finding with { Location = type.Location });
                if (type?.DeclarationChange is ModifiedDeclaration && id.CanBeDeclaredByType)
                {
                    consumed.Add(type);
                }

                continue;
            }

            findings.Add(finding with { Location = match.Location });
            consumed.Add(match);
            if (id.Kind == 'T' && declarationChange is AddedDeclaration or RemovedDeclaration)
            {
                // A type that was added or removed takes the members that were added or removed with it. What changed in a type that is still there is told by the findings and changes of its members.
                var prefix = declarationChange.Declaration.Key + "|";
                var isAdded = declarationChange is AddedDeclaration;
                consumed.UnionWith(sourceChanges.Changes.Where(x => x.Assembly == match.Assembly && x.DeclarationChange is { } change && (isAdded ? change is AddedDeclaration : change is RemovedDeclaration) && change.Declaration.Key.StartsWith(prefix, StringComparison.Ordinal)));
            }
        }

        findings.AddRange(sourceChanges.Changes.Where(x => !consumed.Contains(x)).Select(x => new PackageFinding(x.Rule, x.Subject, x.Message, x.Assembly, x.Frameworks, x.Location)));
        return comparison with
        {
            Findings = findings.ToValueArray(),
            Notes = comparison.Notes.Concat(sourceChanges.Notes).Distinct(StringComparer.Ordinal).ToValueArray(),
        };
    }

    private static SourceChange? FindDeclaration(DocumentationId id, string assembly, ValueArray<SourceChange> changes, HashSet<SourceChange> consumed)
    {
        // A declaration that another finding is about already is taken only when there is none that matches as well.
        var candidates = changes
            .Where(x => x.DeclarationChange != null && string.Equals(x.Assembly, assembly, StringComparison.OrdinalIgnoreCase))
            .Select(x => (Change: x, Score: Match(id, x.DeclarationChange!.Value)))
            .Where(x => x.Score != null)
            .OrderBy(x => x.Score)
            .ThenBy(x => consumed.Contains(x.Change) ? 1 : 0)
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var (change, score) = candidates[0];
        if (score <= DocumentationId.SameParametersButNullability)
        {
            return change;
        }

        // Types that the text of a declaration does not tell, such as an alias, make an id and its declaration differ while they have as many parameters.
        // That is taken only for a declaration whose signature changed, or that no other overload of its file has as many parameters as, and only when it is the only one,
        // because a finding without a change of its own, such as one that #nullable gives, would take the change of another overload. Another number of parameters is another overload.
        if (score == DocumentationId.SameNumberOfParameters)
        {
            var changedSignatures = candidates.Where(x => x.Score == DocumentationId.SameNumberOfParameters && (x.Change.IsSoleOverload || HasChangedSignature(x.Change.DeclarationChange!.Value))).ToList();
            return changedSignatures.Count == 1 ? changedSignatures[0].Change : null;
        }

        return null;
    }

    private static bool HasChangedSignature(DeclarationChange change)
    {
        return change is AddedDeclaration or RemovedDeclaration || (change is ModifiedDeclaration modifiedDeclaration && !string.Equals(modifiedDeclaration.OldDeclaration.Key, modifiedDeclaration.Declaration.Key, StringComparison.Ordinal));
    }

    private static int? Match(DocumentationId id, DeclarationChange change)
    {
        if (change is ModifiedDeclaration modifiedDeclaration)
        {
            var score = id.Match(modifiedDeclaration.Declaration);
            var oldScore = id.Match(modifiedDeclaration.OldDeclaration);
            return score == null ? oldScore : oldScore == null ? score : Math.Min(score.Value, oldScore.Value);
        }

        return id.Match(change.Declaration);
    }

    private static bool CompareSourceFile(
        List<ShippedAssembly> assemblies,
        string? oldPath,
        string? path,
        string? oldText,
        string? text,
        string relativePath,
        string oldRelativePath,
        Dictionary<string, List<SourceChange>> changes,
        Dictionary<string, List<string>> notes,
        SourceComparisonOptions options,
        CancellationToken cancellationToken)
    {
        // Each side of the change belongs to the assemblies that compile it: a file that moved from one project to another left one assembly and joined the other,
        // and a file that was renamed to a file that is not compiled left its assembly.
        var hasOldSource = oldPath != null && IsSourceFile(oldPath);
        var hasNewSource = path != null && IsSourceFile(path);
        var oldOwners = hasOldSource ? GetOwners(assemblies, oldPath!) : [];
        var newOwners = hasNewSource ? GetOwners(assemblies, path!) : [];
        if (oldOwners.Count == 0 && newOwners.Count == 0)
        {
            return false;
        }

        // A side whose text is not known cannot be compared, and a file whose code is not known is not taken to have no change.
        var isOldTextUnknown = hasOldSource && oldText == null;
        var isNewTextUnknown = hasNewSource && text == null;
        var groups = new (List<ShippedAssembly> Owners, string? OldText, string? Text, bool IsUnknown)[]
        {
            (oldOwners.Intersect(newOwners).ToList(), oldText, text, isOldTextUnknown || isNewTextUnknown),
            (oldOwners.Except(newOwners).ToList(), oldText, null, isOldTextUnknown),
            (newOwners.Except(oldOwners).ToList(), null, text, isNewTextUnknown),
        };
        foreach (var (owners, groupOldText, groupText, isUnknown) in groups.Where(x => x.Owners.Count > 0))
        {
            if (isUnknown)
            {
                var side = isOldTextUnknown && isNewTextUnknown ? "before and after" : isOldTextUnknown ? "before" : "after";
                foreach (var assembly in owners)
                {
                    changes[assembly.Package.Id].Add(new SourceChange(VersioningRules.NonPublicChanged, relativePath, $"The file changed, and its text {side} the change is not known, so its declarations are not compared.", assembly.FileName, assembly.FrameworkNames, path == null ? new SourceLocation(oldRelativePath, 0, true) : new SourceLocation(relativePath, 0), null));
                    notes[assembly.Package.Id].Add($"The text of {relativePath} {side} the change is not known, so what changed in it for {assembly.Package} is not analyzed.");
                }

                continue;
            }

            foreach (var change in CompareDeclarations(owners, groupOldText, groupText, relativePath, oldRelativePath, options, cancellationToken))
            {
                changes[change.Package.Id].Add(change.Change);
            }
        }

        return true;
    }

    private static void PairMovedDeclarations(List<SourceChange> changes, bool comparesApi)
    {
        // A declaration that was removed from one file of an assembly and added to another one moved: it is written somewhere else (PA04),
        // or, when its tokens changed as well, it changed. A declaration inside a type that moved with it is no change of its own.
        var moves = changes
            .Where(x => x.DeclarationChange is { } change && change is AddedDeclaration or RemovedDeclaration && change.Declaration.Kind is not (DeclarationKind.UsingDirectives or DeclarationKind.AssemblyAttributes or DeclarationKind.TopLevelStatements))
            .GroupBy(x => (x.Assembly, x.DeclarationChange!.Value.Declaration.Key, x.DeclarationChange!.Value.Declaration.Kind))
            .Select(x => (Removed: x.Where(change => change.DeclarationChange is RemovedDeclaration).ToList(), Added: x.Where(change => change.DeclarationChange is AddedDeclaration).ToList()))
            .Where(x => x.Removed.Count == 1 && x.Added.Count == 1 && !PathComparer.Equals(x.Removed[0].Location.Path, x.Added[0].Location.Path))
            .Select(x => (Removed: x.Removed[0], Added: x.Added[0]))
            .ToList();
        var movedKeys = moves.Select(x => (x.Added.Assembly, x.Added.DeclarationChange!.Value.Declaration.Key)).ToHashSet();
        foreach (var (removed, added) in moves)
        {
            var oldDeclaration = removed.DeclarationChange!.Value.Declaration;
            var declaration = added.DeclarationChange!.Value.Declaration;
            var frameworks = removed.Frameworks.Concat(added.Frameworks).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToValueArray();
            changes.Remove(removed);
            var index = changes.IndexOf(added);
            changes.RemoveAt(index);
            var isUnchanged = oldDeclaration.Hash == declaration.Hash;
            if (isUnchanged && declaration.ContainerKey != null && movedKeys.Contains((added.Assembly, declaration.ContainerKey)))
            {
                continue;
            }

            var modifiedDeclaration = new ModifiedDeclaration(oldDeclaration, declaration);
            var (rule, message) = isUnchanged
                ? (VersioningRules.SameApiWrittenDifferently, $"{Capitalize(Describe(declaration))} moved from {removed.Location.Path}, {DescribeApi(comparesApi, "it")}")
                : Classify(modifiedDeclaration, comparesApi);
            changes.Insert(index, added with { Rule = rule, Message = message, Frameworks = frameworks, DeclarationChange = modifiedDeclaration, IsSoleOverload = added.IsSoleOverload && removed.IsSoleOverload });
        }
    }

    private static List<Package> GetPackingPackages(IReadOnlyList<Package> packages, string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return [];
            }

            // A packed file has the name of the file in the repository, which a package may pack in another folder, such as content/ or its root, and the same content.
            var fileName = Path.GetFileName(path);
            var hash = PackageReader.GetHashOfFile(fileName, File.ReadAllBytes(path));
            return packages.Where(x => x.Files.Any(file => string.Equals(file.Hash, hash, StringComparison.Ordinal) && string.Equals(Path.GetFileName(file.Path), fileName, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsSameXml(string? oldText, string? text)
    {
        // The texts are compared as XML without comments and whitespace between elements, and a text that is not XML is not the same.
        if (oldText == null || text == null)
        {
            return false;
        }

        try
        {
            return XNode.DeepEquals(ParseWithoutComments(oldText), ParseWithoutComments(text));
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static XDocument ParseWithoutComments(string text)
    {
        var document = XDocument.Parse(text);
        document.DescendantNodes().OfType<XComment>().ToList().ForEach(x => x.Remove());
        document.Declaration = null;
        return document;
    }

    private static List<ShippedAssembly> GetOwners(List<ShippedAssembly> assemblies, string path)
    {
        // The debug information names the files an assembly was compiled from. A file that it does not name, such as one that was deleted, is in the directory of its project.
        var owners = assemblies.Where(x => x.Documents.Contains(path)).ToList();
        return owners.Count > 0 ? owners : assemblies.Where(x => x.IsInProject(path)).ToList();
    }

    private static (List<ShippedAssembly> Owners, bool IsImported) GetBuildFileOwners(List<ShippedAssembly> assemblies, string[] paths, string root, List<string> changedProjectPaths)
    {
        // A build file such as Directory.Build.props is for the projects below its directory. One in the directory of a project, such as build/Shop.targets, belongs to that project.
        // One in a directory without projects, such as eng/Versions.props, is imported by path, and which projects import it takes reading them as MSBuild does, so it is taken to be for all of them.
        // A project is one of any language, and one that the change deleted was there as well.
        var directories = paths.Select(x => Path.GetDirectoryName(x)!).ToList();
        var owners = assemblies.Where(x => x.ProjectDirectories.Any(projectDirectory => directories.Any(directory => IsInDirectory(projectDirectory, directory)))).ToList();
        if (owners.Count > 0
            || assemblies.Any(x => paths.Any(x.IsInProject))
            || directories.Any(x => !IsInDirectory(x, root) || changedProjectPaths.Any(path => IsInDirectory(path, x)) || HasProjectBelow(x) || HasProjectAbove(x, root)))
        {
            return (owners, false);
        }

        return (assemblies.Where(x => x.ProjectFilePaths.Count > 0).ToList(), true);
    }

    private static bool HasProjectBelow(string directory)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.Exists(directory) && Directory.EnumerateFiles(directory, AnyProjectFilePattern, options).Any(IsProjectFile);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasProjectAbove(string directory, string root)
    {
        // The root itself is left out: a project there would make every build file one of its own.
        for (var current = Path.GetDirectoryName(directory); current != null && IsInDirectory(current, root) && !PathComparer.Equals(current, root); current = Path.GetDirectoryName(current))
        {
            try
            {
                if (Directory.Exists(current) && Directory.EnumerateFiles(current, AnyProjectFilePattern).Any(IsProjectFile))
                {
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsProjectFile(string path)
    {
        return Path.GetExtension(path).EndsWith(ProjectExtensionEnd, StringComparison.OrdinalIgnoreCase);
    }

    private static FileChange Resolve(FileChange fileChange, PhysicalPath physicalPath)
    {
        return fileChange switch
        {
            AddedFile addedFile => addedFile with { Path = physicalPath.GetFile(addedFile.Path) },
            ModifiedFile modifiedFile => modifiedFile with { Path = physicalPath.GetFile(modifiedFile.Path) },
            DeletedFile deletedFile => deletedFile with { Path = physicalPath.GetFile(deletedFile.Path) },
            RenamedFile renamedFile => renamedFile with { OldPath = physicalPath.GetFile(renamedFile.OldPath), Path = physicalPath.GetFile(renamedFile.Path) },
        };
    }

    private static IEnumerable<(Package Package, SourceChange Change)> CompareDeclarations(
        List<ShippedAssembly> owners,
        string? oldText,
        string? text,
        string relativePath,
        string oldRelativePath,
        SourceComparisonOptions options,
        CancellationToken cancellationToken)
    {
        // Each framework parses the file with its own preprocessor symbols, and a change counts for the frameworks whose code it changes.
        var found = new Dictionary<(ShippedAssembly Assembly, string Key), (DeclarationChange Change, List<string> Frameworks, bool IsSoleOverload)>();
        var order = new List<(ShippedAssembly Assembly, string Key)>();
        foreach (var group in owners.SelectMany(x => x.Frameworks.Select(framework => (Assembly: x, framework.Framework, framework.ParseOptions))).GroupBy(x => GetKey(x.ParseOptions)))
        {
            var parseOptions = group.First().ParseOptions;
            var oldDeclarations = SourceDeclaration.Parse(oldText ?? string.Empty, parseOptions, cancellationToken);
            var declarations = SourceDeclaration.Parse(text ?? string.Empty, parseOptions, cancellationToken);
            var declarationChanges = DeclarationChange.Compare(oldDeclarations, declarations);
            var shapes = oldDeclarations.Concat(declarations).Select(x => (Shape: GetShape(x), x.Key)).Distinct().ToLookup(x => x.Shape, x => x.Key);
            foreach (var declarationChange in declarationChanges)
            {
                var key = (declarationChange is RemovedDeclaration ? "-" : "+") + declarationChange.Declaration.Key;
                foreach (var target in group)
                {
                    if (!found.TryGetValue((target.Assembly, key), out var entry))
                    {
                        entry = (declarationChange, [], IsSoleOverload(declarationChange, shapes));
                        found.Add((target.Assembly, key), entry);
                        order.Add((target.Assembly, key));
                    }

                    var frameworkName = target.Framework.GetShortFolderName();
                    if (!entry.Frameworks.Contains(frameworkName, StringComparer.Ordinal))
                    {
                        entry.Frameworks.Add(frameworkName);
                    }
                }
            }
        }

        foreach (var assembly in owners)
        {
            var keys = order.Where(x => x.Assembly == assembly).ToList();
            var comparesApi = ComparesApi(options, assembly.Package.Id);
            if (keys.Count == 0)
            {
                // Before a build, the documentation file that a build packs is not there to compare, and a change of a documentation comment changes it.
                if ((!comparesApi || !options.ComparesDocumentationFiles) && assembly.HasDocumentationFile && HaveDocumentationCommentsChanged(oldText, text, assembly.Frameworks.Select(x => x.ParseOptions), cancellationToken))
                {
                    yield return (assembly.Package, new SourceChange(VersioningRules.PackedFilesChanged, relativePath, "Only comments changed, and documentation comments among them, so the documentation file that the build writes, and the package packs, changes.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                    continue;
                }

                yield return (assembly.Package, new SourceChange(VersioningRules.FormattingChanged, relativePath, "Only whitespace, comments, or code that the preprocessor symbols of the build leave out changed.", assembly.FileName, assembly.FrameworkNames, new SourceLocation(relativePath, 0), null));
                continue;
            }

            foreach (var key in keys)
            {
                var (declarationChange, frameworks, isSoleOverload) = found[key];
                var (rule, message) = Classify(declarationChange, comparesApi);
                var declaration = declarationChange.Declaration;
                var location = declarationChange is RemovedDeclaration ? new SourceLocation(oldRelativePath, declaration.Line, true) : new SourceLocation(relativePath, declaration.Line);
                yield return (assembly.Package, new SourceChange(rule, GetSubject(declaration, relativePath), message, assembly.FileName, frameworks.Order(StringComparer.Ordinal).ToValueArray(), location, declarationChange) { IsSoleOverload = isSoleOverload });
            }
        }
    }

    private static (string? ContainerKey, DeclarationKind Kind, string Name, int Parameters, int Arity) GetShape(SourceDeclaration declaration)
    {
        var (parameters, arity) = DocumentationId.GetShape(declaration.Key);
        return (declaration.ContainerKey, declaration.Kind, declaration.Name, parameters, arity);
    }

    private static bool IsSoleOverload(DeclarationChange change, ILookup<(string? ContainerKey, DeclarationKind Kind, string Name, int Parameters, int Arity), string> shapes)
    {
        // No other declaration of the file, before or after the change, has the same name and as many parameters.
        var ownKeys = change is ModifiedDeclaration modifiedDeclaration ? [modifiedDeclaration.OldDeclaration.Key, modifiedDeclaration.Declaration.Key] : new[] { change.Declaration.Key };
        var shape = GetShape(change.Declaration);
        return shapes[shape].All(x => ownKeys.Contains(x, StringComparer.Ordinal)) && (change is not ModifiedDeclaration modified || shapes[GetShape(modified.OldDeclaration)].All(x => ownKeys.Contains(x, StringComparer.Ordinal)));
    }

    private static string DescribeCompared(SourceComparisonOptions options, string packages)
    {
        // Against packages, what a project file changes in the packages is compared. Against the sources of the base, both versions are compiled with the project as it is.
        return options.ComparesPackages
            ? $"the frameworks, the dependencies and the files of the {packages} are compared, and what else it changes is not analyzed."
            : "the sources at the base are compiled with the projects as they are now, so what it changes is not analyzed.";
    }

    private static (VersioningRule Rule, string Message) Classify(DeclarationChange change, bool comparesApi)
    {
        var declaration = change.Declaration;
        if (declaration.Kind == DeclarationKind.UsingDirectives)
        {
            return (VersioningRules.ResourcesOrUsingsChanged, "The using directives changed.");
        }

        var description = Describe(declaration);
        return change switch
        {
            ModifiedDeclaration when declaration.Kind == DeclarationKind.AssemblyAttributes => (VersioningRules.NonPublicChanged, $"{Capitalize(description)} changed, {DescribeApi(comparesApi, "them")}"),
            ModifiedDeclaration => (VersioningRules.BodyChanged, $"{Capitalize(description)} changed, {DescribeApi(comparesApi, "it")}"),
            AddedDeclaration => (VersioningRules.NonPublicChanged, $"{Capitalize(description)} was added, {DescribeApi(comparesApi, "it")}"),
            RemovedDeclaration => (VersioningRules.NonPublicChanged, $"{Capitalize(description)} was removed, {DescribeApi(comparesApi, "it")}"),
        };
    }

    private static string DescribeApi(bool comparesApi, string subject)
    {
        // Without the API, a changed declaration is taken to leave it as it is.
        return comparesApi ? $"and the public API shows no difference for {subject}." : "and the public API is not compared, so the change is taken to leave it as it is.";
    }

    private static bool ComparesApi(SourceComparisonOptions options, string packageId)
    {
        return options.ComparesApi && !options.PackagesWithoutApi.Contains(packageId);
    }

    private static bool HaveDocumentationCommentsChanged(string? oldText, string? text, IEnumerable<CSharpParseOptions> parseOptions, CancellationToken cancellationToken)
    {
        // The documentation comments that a framework compiles, with their lines trimmed, since the documentation file has their text without the indentation.
        return parseOptions.GroupBy(GetKey).Select(x => x.First()).Any(x => !GetDocumentationComments(oldText, x, cancellationToken).SequenceEqual(GetDocumentationComments(text, x, cancellationToken), StringComparer.Ordinal));
    }

    private static IEnumerable<string> GetDocumentationComments(string? text, CSharpParseOptions parseOptions, CancellationToken cancellationToken)
    {
        var root = CSharpSyntaxTree.ParseText(text ?? string.Empty, parseOptions.WithDocumentationMode(DocumentationMode.Parse), cancellationToken: cancellationToken).GetRoot(cancellationToken);
        return root.DescendantTrivia()
            .Where(x => x.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || x.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            .Select(x => string.Join("\n", x.ToFullString().Split('\n').Select(line => line.Trim())))
            .ToList();
    }

    private static string Describe(SourceDeclaration declaration)
    {
        var container = declaration.ContainerMetadataName == null ? null : Normalize(declaration.ContainerMetadataName);
        var member = container == null ? declaration.Name : $"{container}.{declaration.Name}";
        return declaration.Kind switch
        {
            DeclarationKind.Type => $"the type '{Normalize(declaration.MetadataName ?? declaration.Name)}'",
            DeclarationKind.Method => $"the method '{member}'",
            DeclarationKind.Constructor => declaration.Name switch
            {
                ".cctor" => $"the static constructor of '{container}'",
                "Finalize" => $"the finalizer of '{container}'",
                _ => $"a constructor of '{container}'",
            },
            DeclarationKind.Operator => $"the operator '{declaration.Name}' of '{container}'",
            DeclarationKind.Property => $"the property '{member}'",
            DeclarationKind.Indexer => $"an indexer of '{container}'",
            DeclarationKind.Event => $"the event '{member}'",
            DeclarationKind.Field => declaration.IsConstant ? $"the constant '{member}'" : $"the field '{member}'",
            DeclarationKind.EnumMember => $"the enum member '{member}'",
            DeclarationKind.TopLevelStatements => "the top level statements",
            DeclarationKind.AssemblyAttributes => "the attributes of the assembly",
            _ => "the using directives",
        };
    }

    private static string GetSubject(SourceDeclaration declaration, string relativePath)
    {
        return declaration.Kind switch
        {
            DeclarationKind.Type => Normalize(declaration.MetadataName ?? declaration.Name),
            DeclarationKind.TopLevelStatements or DeclarationKind.AssemblyAttributes or DeclarationKind.UsingDirectives => relativePath,
            _ => declaration.ContainerMetadataName == null ? declaration.Name : $"{Normalize(declaration.ContainerMetadataName)}.{declaration.Name}",
        };
    }

    private static string Normalize(string metadataName)
    {
        return metadataName.Replace('+', '.');
    }

    private static string Capitalize(string text)
    {
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string GetKey(CSharpParseOptions parseOptions)
    {
        return parseOptions.LanguageVersion + ":" + string.Join(",", parseOptions.PreprocessorSymbolNames.Order(StringComparer.Ordinal));
    }

    private static (string? OldPath, string? Path, string? OldText, string? Text) GetTexts(FileChange fileChange)
    {
        // A change whose new text is not given has the text that the file has on disk.
        return fileChange switch
        {
            AddedFile addedFile => (null, addedFile.Path, null, addedFile.Text ?? ReadText(addedFile.Path)),
            ModifiedFile modifiedFile => (modifiedFile.Path, modifiedFile.Path, modifiedFile.OldText, modifiedFile.Text ?? ReadText(modifiedFile.Path)),
            DeletedFile deletedFile => (deletedFile.Path, null, deletedFile.OldText, null),
            RenamedFile renamedFile => (renamedFile.OldPath, renamedFile.Path, renamedFile.OldText, renamedFile.Text ?? ReadText(renamedFile.Path)),
        };
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) && (path.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase) || IsBuildFile(path) || IsProjectFile(path)) ? File.ReadAllText(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSourceFile(string path)
    {
        return path.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBuildFile(string path)
    {
        var fileName = Path.GetFileName(path);
        return BuildFileExtensions.Any(x => fileName.EndsWith(x, StringComparison.OrdinalIgnoreCase)) || BuildFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsInDirectory(string path, string directory)
    {
        // A root such as C:\ or / keeps its separator.
        var fullDirectory = Path.TrimEndingDirectorySeparator(directory);
        return PathComparer.Equals(path, fullDirectory)
            || (Path.EndsInDirectorySeparator(fullDirectory)
                ? path.StartsWith(fullDirectory, PathComparison)
                : path.StartsWith(fullDirectory + Path.DirectorySeparatorChar, PathComparison) || path.StartsWith(fullDirectory + Path.AltDirectorySeparatorChar, PathComparison));
    }

    private static string? GetRelativePath(string root, string path)
    {
        // A change outside the repository, such as one a change source plugin gives, is not one of its files.
        return IsInDirectory(path, root) ? Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, PathSeparator) : null;
    }

    private static bool IsOutput(string relativePath)
    {
        return relativePath.Split(PathSeparator, Path.DirectorySeparatorChar).SkipLast(1).Any(x => OutputDirectoryNames.Contains(x, StringComparer.OrdinalIgnoreCase));
    }

    private static bool IsAddedSinceBase(List<ShippedAssembly> assemblies, string root, HashSet<string> addedPaths, List<string> basePaths)
    {
        // A package is new when every one of its assemblies is. An assembly whose project is found is new when its project is not from the base,
        // and only one whose project is not found falls back to every source file that its debug information names having been added.
        return assemblies.Count > 0 && assemblies.All(x => x.ProjectFilePaths.Count > 0
            ? !IsProjectFromBase(x, addedPaths, basePaths)
            : x.Documents.Where(document => GetRelativePath(root, document) is { } relativePath && !IsOutput(relativePath)).ToList() is { Count: > 0 } documents && documents.All(addedPaths.Contains));
    }

    private static bool IsProjectFromBase(ShippedAssembly assembly, HashSet<string> addedPaths, List<string> basePaths)
    {
        // A project is from the base when its project file was not added, or when a file in its directory was there at the base or came from a file that was,
        // which a project that was moved, with a project file rewritten so much that git sees it as deleted and added, has.
        return assembly.ProjectFilePaths.Any(projectFilePath => !addedPaths.Contains(projectFilePath) || basePaths.Any(path => IsInDirectory(path, Path.GetDirectoryName(projectFilePath)!)));
    }

    private static ValueArray<string> GetProjectFilePaths(Package package, List<ShippedAssembly> assemblies)
    {
        // The project of the assembly with the name of the package, which is the one that packs it, comes first.
        return assemblies
            .SelectMany(x => x.ProjectFilePaths)
            .Distinct(PathComparer)
            .OrderBy(x => string.Equals(Path.GetFileNameWithoutExtension(x), package.Id, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(x => x, StringComparer.Ordinal)
            .ToValueArray();
    }

    private static IEnumerable<ShippedAssembly> GetAssemblies(Package package, string root, IReadOnlyList<SourceRoot> sourceRoots, PhysicalPath physicalPath)
    {
        var names = package.DebugInformation.Select(x => x.Name).Concat(package.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Name)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var debugInformation = package.DebugInformation.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            var documents = debugInformation.SelectMany(x => x.DebugInformation.Map(sourceRoots).Documents).Where(Path.IsPathRooted).Select(physicalPath.GetFile).ToHashSet(PathComparer);
            var frameworks = debugInformation.Count > 0
                ? debugInformation.Select(x => (x.Framework, x.DebugInformation.GetParseOptions())).ToList()
                : package.Frameworks.Where(x => x.Assemblies.Any(assembly => string.Equals(assembly.Name, name, StringComparison.OrdinalIgnoreCase))).Select(x => (x.Framework, DefaultParseOptions)).ToList();

            // Several projects can build an assembly of one name for one package, such as a .NET tool with a project for each version of .NET.
            var projectFilePaths = debugInformation.Select(x => x.ProjectFilePath).OfType<string>().Distinct(PathComparer).ToList();
            if (projectFilePaths.Count == 0 && (BuildOutputReader.FindProjectFile(root, name) ?? FindProjectFile(documents, root)) is { } projectFilePath)
            {
                projectFilePaths.Add(projectFilePath);
            }

            var fileName = debugInformation.FirstOrDefault()?.FileName ?? package.Frameworks.SelectMany(x => x.Assemblies).First(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).FileName;
            var isBroughtByTool = debugInformation.Count > 0 && debugInformation.All(x => x.IsTool && !x.IsToolEntryPoint);
            yield return new ShippedAssembly(package, fileName, documents, frameworks, projectFilePaths, debugInformation.Count > 0)
            {
                IsBroughtByTool = isBroughtByTool,
                IsTool = debugInformation.Any(x => x.IsTool),
                HasDocumentationFile = debugInformation.Any(x => x.HasDocumentationFile),
            };
        }
    }

    private static string? FindProjectFile(IEnumerable<string> documents, string root)
    {
        // The project is the one in the directory above most of the source files.
        return documents
            .Where(x => GetRelativePath(root, x) is { } relativePath && !IsOutput(relativePath))
            .Select(x => FindProjectFileAbove(Path.GetDirectoryName(x)!, root))
            .OfType<string>()
            .GroupBy(x => x, PathComparer)
            .OrderByDescending(x => x.Count())
            .Select(x => x.Key)
            .FirstOrDefault();
    }

    private static string? FindProjectFileAbove(string directory, string root)
    {
        for (var current = directory; current != null && IsInDirectory(current, root); current = PathComparer.Equals(current, root) ? null : Path.GetDirectoryName(current))
        {
            if (Directory.Exists(current) && Directory.GetFiles(current, ProjectFilePattern) is { Length: 1 } projectFiles)
            {
                return projectFiles[0];
            }
        }

        return null;
    }

    private sealed class ShippedAssembly(Package package, string fileName, HashSet<string> documents, List<(NuGetFramework Framework, CSharpParseOptions ParseOptions)> frameworks, IReadOnlyList<string> projectFilePaths, bool hasDebugInformation)
    {
        public Package Package { get; } = package;

        public string FileName { get; } = fileName;

        public HashSet<string> Documents { get; } = documents;

        public List<(NuGetFramework Framework, CSharpParseOptions ParseOptions)> Frameworks { get; } = frameworks;

        public ValueArray<string> FrameworkNames { get; } = frameworks.Select(x => x.Framework.GetShortFolderName()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToValueArray();

        public IReadOnlyList<string> ProjectFilePaths { get; } = projectFilePaths;

        public IReadOnlyList<string> ProjectDirectories { get; } = projectFilePaths.Select(x => Path.GetDirectoryName(x)!).ToList();

        public bool HasDebugInformation { get; } = hasDebugInformation;

        public bool IsBroughtByTool { get; init; }

        public bool IsTool { get; init; }

        public bool HasDocumentationFile { get; init; }

        public bool IsInProject(string path)
        {
            return this.ProjectDirectories.Any(x => IsInProject(path, x));
        }

        private static bool IsInProject(string path, string projectDirectory)
        {
            // A file is in the project when it is in the directory of the project, outside of the output of builds, and no other project is in a directory between them.
            if (!IsInDirectory(path, projectDirectory) || PathComparer.Equals(path, projectDirectory))
            {
                return false;
            }

            var relativePath = Path.GetRelativePath(projectDirectory, path);
            if (IsOutput(relativePath))
            {
                return false;
            }

            for (var directory = Path.GetDirectoryName(path); directory != null && !PathComparer.Equals(directory, projectDirectory); directory = Path.GetDirectoryName(directory))
            {
                if (Directory.Exists(directory) && Directory.GetFiles(directory, ProjectFilePattern).Length > 0)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
