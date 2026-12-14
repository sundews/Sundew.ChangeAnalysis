// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SourceBaseComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Sources;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Compares the public API of a package with that of its sources as they were at the base, which needs no package of the base: a pull request, uncommitted work, or a repository before its first release.
/// The debug information of each assembly records how the compiler was run: the source files, the options and the assemblies it was compiled against, which are found by the ids of their modules.
/// The sources are compiled twice with the same options and references: as they are, and with the changes undone. Both compilations have the code that generators wrote in the current build,
/// and the files and options that the project gives the current build, so a change that only shows in them is not seen, and a warning says so when a project or build file changed.
/// The frameworks, the dependencies and the files of the package are not compared.
/// </summary>
public static class SourceBaseComparer
{
    private const string SourceFileExtension = ".cs";
    private const string ProjectFilePattern = "*.csproj";
    private const int MaximumNamesInNote = 5;
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Compares the specified package with its sources as they were at the base.
    /// </summary>
    /// <param name="package">The package that was built from the repository as it is, with debug information that records how its assemblies were compiled.</param>
    /// <param name="changeSet">The changes of the repository since the base, with the texts of the files before them.</param>
    /// <param name="options">The options.</param>
    /// <param name="sourceChanges">The changes of the sources of the package, which tell whether a project or build file changed, or <c>null</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The comparison, whose base package is the package with the version of the base, see <see cref="PackageComparison.IsSourceBase"/>.</returns>
    public static PackageComparison Compare(Package package, ChangeSet changeSet, SourceBaseOptions options, PackageSourceChanges? sourceChanges = null, CancellationToken cancellationToken = default)
    {
        var physicalPath = new PhysicalPath();
        var root = physicalPath.GetDirectory(options.RepositoryPath);
        var sourceRoots = options.SourceRoots ?? [SourceRoot.ForRepository(root)];
        var notes = new List<string>();
        var findings = new PackageComparer.FindingList();
        var resolvers = new Dictionary<string, ReferenceResolver>(PathComparer);
        var hasBuildFileChange = sourceChanges?.Changes.Any(x => x.Rule == VersioningRules.BuildFileChanged) == true;

        // The public API of the assemblies of a tool is no contract of the package, so they are not compiled: the changes of their sources are told by SourceComparer.
        var assemblyNames = package.Frameworks.SelectMany(x => x.Assemblies).Select(x => x.Name).Concat(package.DebugInformation.Where(x => !x.IsTool).Select(x => x.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach (var name in assemblyNames)
        {
            var debugInformation = package.DebugInformation.Where(x => !x.IsTool && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.CompilationInputs.CanCompile).ToList();
            if (debugInformation.Count == 0)
            {
                notes.Add($"{package} has no debug information that records how {name} was compiled, so its sources are not compiled and its public API is not compared.");
                continue;
            }

            foreach (var information in debugInformation)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var inputs = information.CompilationInputs.Map(sourceRoots);
                var documents = inputs.Documents.Where(Path.IsPathRooted).Select(physicalPath.GetFile).Where(x => IsInDirectory(x, root)).ToList();
                if (documents.Count == 0)
                {
                    notes.Add($"The source files of {information.FileName} for {information.Framework.GetShortFolderName()} are not in the repository as its debug information names them, such as {inputs.Documents.FirstOrDefault()}, so its public API is not compared: a build that maps its paths elsewhere than /_/ needs those source roots.");
                    continue;
                }

                // The project is the one with the name of the assembly, or the one in the directory above most of its source files.
                var projectFilePath = BuildOutputReader.FindProjectFile(root, name) ?? FindProjectFile(documents, root);
                var projectDirectory = projectFilePath == null ? null : Path.GetDirectoryName(projectFilePath);
                if (!IsChanged(inputs, changeSet, projectDirectory, physicalPath))
                {
                    continue;
                }

                if (!resolvers.TryGetValue(projectFilePath ?? string.Empty, out var resolver))
                {
                    resolver = ReferenceResolver.ForProject(projectFilePath, options.ReferenceDirectories, root);
                    resolvers.Add(projectFilePath ?? string.Empty, resolver);
                }

                var compilations = Compile(name, inputs, changeSet, resolver, projectDirectory, cancellationToken);
                notes.AddRange(compilations.Notes.Select(x => $"{information.FileName} for {information.Framework.GetShortFolderName()}: {x}"));
                var comparison = ApiComparer.Compare(compilations.Base.Assembly, compilations.Current.Assembly, options.Api, cancellationToken);
                foreach (var finding in comparison.Findings)
                {
                    findings.Add(finding.Rule, finding.SymbolId, finding.Message, information.FileName, information.Framework);
                }

                if (hasBuildFileChange)
                {
                    var generated = inputs.EmbeddedTexts.Keys.Any(x => !File.Exists(x)) ? ", and with the code that generators wrote in it" : string.Empty;
                    notes.Add($"A project or build file of {information.FileName} changed, and both versions of its sources are compiled with the options, the files and the references of the current build{generated}: an API change that comes from them, such as a source file that the project now compiles or leaves out, or a change of a generator, is not seen.");
                }
            }
        }

        var basePackage = package with { Version = options.BaseVersion ?? package.Version, RepositoryCommit = options.BaseCommit };
        return new PackageComparison(basePackage, package, findings.ToValueArray(), notes.Distinct(StringComparer.Ordinal).ToValueArray())
        {
            IsSourceBase = true,
            IsBaseVersionKnown = options.BaseVersion != null,
        };
    }

    /// <summary>
    /// Compiles the sources of an assembly as they were at the base and as they are, with the options and the references that its debug information records.
    /// A file that a change set names more than once has the text of its first change at the base, and a file that was renamed has the text of where it came from.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="inputs">The inputs of the compilation of the assembly, with the paths of its source files as they are on disk, see <see cref="CompilationInputs.Map"/>.</param>
    /// <param name="changeSet">The changes since the base, with the texts of the files before them.</param>
    /// <param name="resolver">Finds the assemblies that the assembly was compiled against.</param>
    /// <param name="projectDirectory">The directory of the project of the assembly: a source file that was deleted or moved away was part of the assembly at the base when it was in it,
    /// or in a directory with source files of the assembly, as a linked file is; or <c>null</c> to only take those in directories with source files of the assembly.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The compilations.</returns>
    public static SourceCompilations Compile(string assemblyName, CompilationInputs inputs, ChangeSet changeSet, ReferenceResolver resolver, string? projectDirectory = null, CancellationToken cancellationToken = default)
    {
        var physicalPath = new PhysicalPath();
        var notes = new List<string>();
        var (states, displaced) = Fold(changeSet, physicalPath);
        var parseOptions = inputs.GetParseOptions();
        var currentTexts = new List<(string Path, string Text)>();
        var baseTexts = new List<(string Path, string Text)>();
        var unknown = new List<string>();
        var documents = inputs.Documents.Select(x => (Document: x, Path: Path.IsPathRooted(x) ? physicalPath.GetFile(x) : x)).ToList();
        var documentPaths = documents.Select(x => x.Path).ToHashSet(PathComparer);
        var ownership = new Ownership(projectDirectory, documentPaths, states.Values.Concat(displaced));
        foreach (var (document, path) in documents)
        {
            // The text that the build had: embedded in the debug information, or the file as it is.
            var text = inputs.EmbeddedTexts.TryGetValue(document, out var embeddedText) ? embeddedText : ReadText(path);
            if (text == null)
            {
                unknown.Add(path);
                continue;
            }

            currentTexts.Add((path, text));
            if (!states.TryGetValue(path, out var state))
            {
                baseTexts.Add((path, text));
            }
            else if (state.BasePath != null && IsSourceFile(state.BasePath) && (PathComparer.Equals(state.BasePath, path) || ownership.IsOfAssembly(state.BasePath)))
            {
                // A file that the assembly had at the base, also under another name. One that came from another project, or from a file that is not compiled, is new to it.
                baseTexts.Add((state.BasePath, GetOldText(state.BaseText, text, state.BasePath, notes)));
            }
        }

        // A source file that the assembly had at the base and that was deleted, or that moved away from it. A file that is still where it was and is not compiled now was not compiled then either.
        foreach (var (path, state) in states.Select(x => (x.Key, x.Value)).Concat(displaced.Select(x => (x.BasePath!, x))))
        {
            if (!IsGoneFromBase(path, state, documentPaths) || !IsSourceFile(state.BasePath!) || !ownership.IsOfAssembly(state.BasePath!))
            {
                continue;
            }

            if (state.BaseText == null)
            {
                notes.Add($"The text of {state.BasePath!} before the change is not known, so the sources at the base are compiled without it.");
                continue;
            }

            baseTexts.Add((state.BasePath!, state.BaseText));
        }

        if (unknown.Count > 0)
        {
            notes.Add($"{Count(unknown.Count, "source file")} of the build {(unknown.Count == 1 ? "is" : "are")} neither on disk nor in the debug information, so both versions are compiled without {(unknown.Count == 1 ? "it" : "them")}: {List(unknown)}.");
        }

        var references = new List<MetadataReference>();
        var missing = new List<string>();
        foreach (var reference in inputs.References)
        {
            if (resolver.Resolve(reference) is { } referencePath)
            {
                var properties = new MetadataReferenceProperties(reference.IsAssembly ? MetadataImageKind.Assembly : MetadataImageKind.Module, reference.Aliases, reference.EmbedsInteropTypes);
                references.Add(MetadataReference.CreateFromFile(referencePath, properties));
            }
            else
            {
                missing.Add(reference.FileName);
            }
        }

        if (missing.Count > 0)
        {
            notes.Add($"{Count(missing.Count, "assembly")} that it was compiled against {(missing.Count == 1 ? "is" : "are")} not found, so a type of {(missing.Count == 1 ? "it" : "them")} is compared by its name: {List(missing)}.");
        }

        var compilationOptions = inputs.GetCompilationOptions();
        return new SourceCompilations(
            CSharpCompilation.Create(assemblyName, Parse(baseTexts, parseOptions, cancellationToken), references, compilationOptions),
            CSharpCompilation.Create(assemblyName, Parse(currentTexts, parseOptions, cancellationToken), references, compilationOptions),
            notes.ToValueArray());
    }

    private static (Dictionary<string, FileState> States, List<FileState> Displaced) Fold(ChangeSet changeSet, PhysicalPath physicalPath)
    {
        // The changes of a file, by where it is now: where it was at the base and its text there, or no path when it is new. A file can be named by several changes, such as one of each commit.
        // A file that was deleted where another one was then renamed to is kept apart, since the base had it.
        var states = new Dictionary<string, FileState>(PathComparer);
        var displaced = new List<FileState>();
        foreach (var change in changeSet.FileChanges)
        {
            switch (change)
            {
                case AddedFile addedFile:
                    var addedPath = physicalPath.GetFile(addedFile.Path);
                    states[addedPath] = states.TryGetValue(addedPath, out var deleted) ? deleted with { Exists = true } : new FileState(null, null, true);
                    break;
                case ModifiedFile modifiedFile:
                    var modifiedPath = physicalPath.GetFile(modifiedFile.Path);
                    if (!states.ContainsKey(modifiedPath))
                    {
                        states[modifiedPath] = new FileState(modifiedPath, modifiedFile.OldText, true);
                    }

                    break;
                case DeletedFile deletedFile:
                    var deletedPath = physicalPath.GetFile(deletedFile.Path);
                    if (!states.TryGetValue(deletedPath, out var existing))
                    {
                        states[deletedPath] = new FileState(deletedPath, deletedFile.OldText, false);
                    }
                    else if (existing.BasePath == null)
                    {
                        states.Remove(deletedPath);
                    }
                    else
                    {
                        states[deletedPath] = existing with { Exists = false };
                    }

                    break;
                case RenamedFile renamedFile:
                    var oldPath = physicalPath.GetFile(renamedFile.OldPath);
                    var newPath = physicalPath.GetFile(renamedFile.Path);
                    var state = states.Remove(oldPath, out var moved) ? moved : new FileState(oldPath, renamedFile.OldText, true);
                    if (states.TryGetValue(newPath, out var replaced) && !replaced.Exists && replaced.BasePath != null)
                    {
                        displaced.Add(replaced);
                    }

                    states[newPath] = state with { Exists = true };
                    break;
            }
        }

        return (states, displaced);
    }

    private static bool IsGoneFromBase(string path, FileState state, HashSet<string> documentPaths)
    {
        // A file that the base had and that is not where it was, or that is not compiled now, under its new name, while it was moved.
        return state.BasePath != null && (!state.Exists || (!documentPaths.Contains(path) && !PathComparer.Equals(state.BasePath, path)));
    }

    private static bool IsChanged(CompilationInputs inputs, ChangeSet changeSet, string? projectDirectory, PhysicalPath physicalPath)
    {
        // The sources of an assembly changed when one of its files did, or a source file that it had at the base was deleted or moved away.
        var documentPaths = inputs.Documents.Where(Path.IsPathRooted).Select(physicalPath.GetFile).ToHashSet(PathComparer);
        var (states, displaced) = Fold(changeSet, physicalPath);
        var ownership = new Ownership(projectDirectory, documentPaths, states.Values.Concat(displaced));
        return states.Any(x => documentPaths.Contains(x.Key))
            || states.Select(x => (x.Key, x.Value)).Concat(displaced.Select(x => (x.BasePath!, x))).Any(x => IsGoneFromBase(x.Item1, x.Item2, documentPaths) && IsSourceFile(x.Item2.BasePath!) && ownership.IsOfAssembly(x.Item2.BasePath!));
    }

    private static string? FindProjectFile(List<string> documents, string root)
    {
        // The project in the directory above most of the source files, outside of the output of builds.
        return documents
            .Where(x => !IsOutput(x, root))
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

    private static string GetOldText(string? oldText, string text, string path, List<string> notes)
    {
        if (oldText != null)
        {
            return oldText;
        }

        notes.Add($"The text of {path} before the change is not known, so the sources at the base are compiled with its text as it is.");
        return text;
    }

    private static IEnumerable<SyntaxTree> Parse(List<(string Path, string Text)> texts, CSharpParseOptions parseOptions, CancellationToken cancellationToken)
    {
        return texts.Select(x => CSharpSyntaxTree.ParseText(SourceText.From(x.Text, Encoding.UTF8), parseOptions, x.Path, cancellationToken));
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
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

    private static bool IsInDirectory(string path, string directory)
    {
        var fullDirectory = Path.TrimEndingDirectorySeparator(directory);
        return PathComparer.Equals(path, fullDirectory)
            || (Path.EndsInDirectorySeparator(fullDirectory)
                ? path.StartsWith(fullDirectory, PathComparison)
                : path.StartsWith(fullDirectory + Path.DirectorySeparatorChar, PathComparison) || path.StartsWith(fullDirectory + Path.AltDirectorySeparatorChar, PathComparison));
    }

    private static bool IsOutput(string path, string directory)
    {
        return Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).SkipLast(1).Any(x => OutputDirectoryNames.Contains(x, StringComparer.OrdinalIgnoreCase));
    }

    private static string Count(int count, string noun)
    {
        return count == 1 ? $"1 {noun}" : $"{count} {(noun.EndsWith('y') ? noun[..^1] + "ies" : noun + "s")}";
    }

    private static string List(List<string> names)
    {
        var listed = string.Join(", ", names.Take(MaximumNamesInNote));
        return names.Count > MaximumNamesInNote ? $"{listed} and {names.Count - MaximumNamesInNote} more" : listed;
    }

    /// <summary>
    /// What a change set says about a file: where it was at the base and its text there, which are <c>null</c> for a file that is new, and whether it is there now.
    /// </summary>
    private sealed record FileState(string? BasePath, string? BaseText, bool Exists);

    /// <summary>
    /// Tells whether a source file that the base had was part of the assembly: it is in the directory of its project, below no other project, now or at the base,
    /// or it is in no project and in a directory that the assembly has source files in, or that the project links source files from.
    /// </summary>
    private sealed class Ownership
    {
        private const string CompileItemName = "Compile";
        private const string IncludeAttributeName = "Include";
        private static readonly string[] ProjectDirectoryProperties = ["$(MSBuildThisFileDirectory)", "$(MSBuildProjectDirectory)"];
        private readonly string? projectDirectory;
        private readonly HashSet<string> documentDirectories;
        private readonly HashSet<string> baseProjectDirectories;
        private readonly List<string> linkedDirectories;

        public Ownership(string? projectDirectory, HashSet<string> documentPaths, IEnumerable<FileState> states)
        {
            this.projectDirectory = projectDirectory == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
            this.documentDirectories = documentPaths.Select(Path.GetDirectoryName).OfType<string>().ToHashSet(PathComparer);

            // A project that was deleted or moved away had its directory at the base, and the files below it were its own.
            this.baseProjectDirectories = states.Select(x => x.BasePath).OfType<string>().Where(x => x.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(Path.GetDirectoryName).OfType<string>().ToHashSet(PathComparer);
            this.linkedDirectories = GetLinkedDirectories(this.projectDirectory);
        }

        public bool IsOfAssembly(string path)
        {
            var owner = this.FindProjectDirectory(path);
            if (owner != null)
            {
                return this.projectDirectory != null && PathComparer.Equals(owner, this.projectDirectory)
                    ? !IsOutput(path, owner)
                    : this.linkedDirectories.Any(x => IsInDirectory(path, x));
            }

            return (Path.GetDirectoryName(path) is { } directory && this.documentDirectories.Contains(directory)) || this.linkedDirectories.Any(x => IsInDirectory(path, x));
        }

        private static List<string> GetLinkedDirectories(string? projectDirectory)
        {
            // The directories outside of the project that its Compile items include files from, such as ..\Shared\**\*.cs.
            var result = new List<string>();
            if (projectDirectory == null)
            {
                return result;
            }

            try
            {
                if (Directory.Exists(projectDirectory) && Directory.GetFiles(projectDirectory, ProjectFilePattern) is { Length: 1 } projectFiles)
                {
                    var project = System.Xml.Linq.XDocument.Load(projectFiles[0]);
                    foreach (var include in project.Descendants().Where(x => x.Name.LocalName == CompileItemName).Select(x => (string?)x.Attribute(IncludeAttributeName)).OfType<string>())
                    {
                        foreach (var pattern in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            var expanded = ProjectDirectoryProperties.Aggregate(pattern, (text, property) => text.Replace(property, projectDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                            if (expanded.Contains("$(", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            var wildcard = expanded.IndexOfAny(['*', '?']);
                            var prefix = wildcard < 0 ? expanded : expanded[..wildcard];
                            var fullPath = Path.GetFullPath(Path.Combine(projectDirectory, prefix.Replace('\\', Path.DirectorySeparatorChar)));
                            var directory = wildcard >= 0 && Path.EndsInDirectorySeparator(prefix) ? Path.TrimEndingDirectorySeparator(fullPath) : Path.GetDirectoryName(fullPath);
                            if (directory != null && !IsInDirectory(directory, projectDirectory))
                            {
                                result.Add(directory);
                            }
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException or NotSupportedException)
            {
                // A project file that cannot be read links nothing that is known.
            }

            return result;
        }

        private string? FindProjectDirectory(string path)
        {
            // The project of a file is the nearest directory above it with a project file, now or at the base.
            for (var current = Path.GetDirectoryName(path); current != null; current = Path.GetDirectoryName(current))
            {
                if ((this.projectDirectory != null && PathComparer.Equals(current, this.projectDirectory)) || this.baseProjectDirectories.Contains(current) || (Directory.Exists(current) && Directory.GetFiles(current, ProjectFilePattern).Length > 0))
                {
                    return current;
                }
            }

            return null;
        }
    }
}
