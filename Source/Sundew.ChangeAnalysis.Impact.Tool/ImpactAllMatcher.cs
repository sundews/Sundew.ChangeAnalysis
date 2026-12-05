// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactAllMatcher.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Finds the first rule that a change matches, which makes every test impacted.
/// </summary>
internal static class ImpactAllMatcher
{
    private const string SourceFileExtension = ".cs";
    private const string ProjectFileExtension = ".csproj";
    private const string CurrentDirectoryPrefix = "./";
    private const string AssemblyIdPrefix = "A:";
    private const string GitDirectoryName = ".git";
    private const char Separator = '/';
    private static readonly string[] OutputDirectoryNames = ["bin", "obj"];
    private static readonly string[] SkippedDirectoryNames = [GitDirectoryName, "bin", "obj", "node_modules"];
    private static readonly bool IsCaseInsensitive = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    private static readonly StringComparer PathComparer = IsCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = IsCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Finds the first of the rules, in the order they are given, that the changes match.
    /// </summary>
    /// <param name="rules">The rules.</param>
    /// <param name="changeSet">The changes.</param>
    /// <param name="result">The result of the analysis of the changes, which has the changed declarations and the changes it could not analyze.</param>
    /// <param name="codeBaseIndex">The index of the projects of the code base.</param>
    /// <param name="rootDirectory">The root directory of the repository, which the paths of the rules are relative to, or <c>null</c> when it is not known.</param>
    /// <returns>The rule and what matched it, or <c>null</c> when no rule matches.</returns>
    public static ImpactAllMatch? Match(IReadOnlyList<ImpactAllRule> rules, ChangeSet changeSet, ImpactAnalysisResult result, CodeBaseIndex codeBaseIndex, string? rootDirectory)
    {
        if (rules.Count == 0)
        {
            return null;
        }

        var context = new MatchContext(changeSet, result, codeBaseIndex, rootDirectory);
        foreach (var rule in rules)
        {
            var match = rule.Kind switch
            {
                ImpactAllRuleKind.Path => context.MatchPath(rule.Pattern) is { } path ? new ImpactAllMatch(rule, path) : null,
                ImpactAllRuleKind.Project => context.MatchProject(rule.Pattern) is (var subject, var project) ? new ImpactAllMatch(rule, subject) { Project = project } : null,
                ImpactAllRuleKind.Namespace => context.MatchNamespace(rule.Pattern) is { } name ? new ImpactAllMatch(rule, name) : null,
                _ => context.MatchUnanalyzed() is { } unanalyzed ? new ImpactAllMatch(rule, unanalyzed) : null,
            };
            if (match != null)
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets a regular expression that matches the paths that the specified glob matches: <c>**</c> stands for any directories, <c>*</c> for any characters but <c>/</c>, and <c>?</c> for one of them.
    /// </summary>
    /// <param name="glob">The glob, relative to the root of the repository.</param>
    /// <returns>The regular expression.</returns>
    public static Regex ToRegex(string glob)
    {
        var pattern = TrimRelativePrefix(glob.Replace('\\', Separator));
        var builder = new StringBuilder("^");
        for (var index = 0; index < pattern.Length; index++)
        {
            var character = pattern[index];
            if (character == '*' && index + 1 < pattern.Length && pattern[index + 1] == '*')
            {
                // ** is any directories, or none, only as a whole part of the path; after a character of a name, the / that follows it is required.
                var isDirectories = (index == 0 || pattern[index - 1] == Separator) && index + 2 < pattern.Length && pattern[index + 2] == Separator;
                builder.Append(isDirectories ? "(?:.*/)?" : ".*");
                index += isDirectories ? 2 : 1;
            }
            else
            {
                builder.Append(character switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(character.ToString()),
                });
            }
        }

        return new Regex(builder.Append('$').ToString(), IsCaseInsensitive ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Gets a value indicating whether the specified qualified name of a declaration is matched by the pattern of a namespace rule:
    /// the name is the pattern or one below it, and a <c>*</c> of the pattern stands for any characters, dots included.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The predicate.</returns>
    public static Func<string, bool> GetNamespacePredicate(string pattern)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return x => x == pattern || x.StartsWith(pattern + ".", StringComparison.Ordinal);
        }

        var regex = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal) + @"(?:\..*)?$", RegexOptions.CultureInvariant);
        return regex.IsMatch;
    }

    private static bool HasWildcard(string pattern)
    {
        return pattern.Contains('*', StringComparison.Ordinal) || pattern.Contains('?', StringComparison.Ordinal);
    }

    private static string TrimRelativePrefix(string path)
    {
        // A path relative to the root may start with ./ or /, but a dot that starts a name is part of it, as in .editorconfig.
        while (true)
        {
            if (path.StartsWith(CurrentDirectoryPrefix, StringComparison.Ordinal))
            {
                path = path[CurrentDirectoryPrefix.Length..];
            }
            else if (path.StartsWith(Separator))
            {
                path = path[1..];
            }
            else
            {
                return path;
            }
        }
    }

    private static string? GetQualifiedName(string documentationCommentId)
    {
        // A documentation comment id is a kind, a colon and the qualified name, followed by the parameters of a member. An assembly is no declaration.
        if (documentationCommentId.Length < 3 || documentationCommentId[1] != ':' || documentationCommentId[0] == 'A')
        {
            return null;
        }

        var name = documentationCommentId[2..];
        var parameters = name.IndexOf('(', StringComparison.Ordinal);
        name = parameters < 0 ? name : name[..parameters];
        return RemoveArity(name);
    }

    private static string RemoveArity(string name)
    {
        return Regex.Replace(name, "`+[0-9]+", string.Empty, RegexOptions.CultureInvariant);
    }

    private static bool IsInDirectory(string path, string directory)
    {
        var fullDirectory = Path.TrimEndingDirectorySeparator(directory);
        return Path.EndsInDirectorySeparator(fullDirectory)
            ? path.StartsWith(fullDirectory, PathComparison)
            : path.StartsWith(fullDirectory + Path.DirectorySeparatorChar, PathComparison) || path.StartsWith(fullDirectory + Path.AltDirectorySeparatorChar, PathComparison);
    }

    private static bool IsOutput(string path, string directory)
    {
        return Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).SkipLast(1).Any(x => OutputDirectoryNames.Contains(x, StringComparer.OrdinalIgnoreCase));
    }

    private static bool HasProjectFile(string directory)
    {
        try
        {
            return Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*" + ProjectFileExtension).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> EnumerateProjectFiles(string root)
    {
        // The directories of git, of build output and of packages have no project files of the repository, and a link may lead out of it.
        var directories = new Stack<string>([root]);
        while (directories.Count > 0)
        {
            var directory = directories.Pop();
            string[] files;
            string[] subdirectories;
            try
            {
                files = Directory.GetFiles(directory, "*" + ProjectFileExtension);
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var subdirectory in subdirectories)
            {
                // Only a link is passed over, and not another kind of reparse point, such as the placeholder of a folder that OneDrive keeps in the cloud.
                if (!SkippedDirectoryNames.Contains(Path.GetFileName(subdirectory), StringComparer.OrdinalIgnoreCase) && !IsLink(subdirectory) && !IsRepository(subdirectory))
                {
                    directories.Push(subdirectory);
                }
            }
        }
    }

    private static bool IsRepository(string directory)
    {
        // A directory with .git of its own is another repository, a submodule or a worktree, whose files are no files of this one.
        var gitPath = Path.Combine(directory, GitDirectoryName);
        return Directory.Exists(gitPath) || File.Exists(gitPath);
    }

    private static bool IsLink(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).LinkTarget != null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static string GetRealPath(string path, int depth = 0)
    {
        // A directory that is a link, such as a symbolic link or a junction, is replaced by what it links to, so that a path given through it and the path git gives are spelled the same.
        // What a link leads to may go through links itself, such as /var on macOS, so it is resolved in full, as far as links that lead to each other allow.
        const int MaximumDepth = 40;
        var fullPath = Path.GetFullPath(path);
        if (depth > MaximumDepth)
        {
            return fullPath;
        }

        var pathRoot = Path.GetPathRoot(fullPath) ?? string.Empty;
        var current = pathRoot;
        foreach (var name in fullPath[pathRoot.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, name);
            try
            {
                var directory = new DirectoryInfo(current);
                if (directory.Exists && directory.LinkTarget != null && directory.ResolveLinkTarget(true) is { } target)
                {
                    current = GetRealPath(Path.TrimEndingDirectorySeparator(target.FullName), depth + 1);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return fullPath;
            }
        }

        return current;
    }

    private static CSharpParseOptions GetParseOptions(ProjectIndex? index)
    {
        // The file is parsed the way its project parses it, as far as the index tells.
        var languageVersion = index != null && LanguageVersionFacts.TryParse(index.LanguageVersion, out var parsedLanguageVersion) ? parsedLanguageVersion : LanguageVersion.Preview;
        return CSharpParseOptions.Default.WithLanguageVersion(languageVersion).WithPreprocessorSymbols(index?.PreprocessorSymbols ?? []);
    }

    private static IEnumerable<string> GetChangedDeclarationNames(string? oldText, string text, CSharpParseOptions parseOptions)
    {
        // A declaration that changed is named by the type it declares, or by the type that contains it and its own name. What is outside of types has no name in a namespace.
        var oldDeclarations = oldText == null ? ImmutableArray<SourceDeclaration>.Empty : SourceDeclaration.Parse(oldText, parseOptions);
        var changes = DeclarationChange.Compare(oldDeclarations, SourceDeclaration.Parse(text, parseOptions));
        foreach (var change in changes)
        {
            var declaration = change.Declaration;
            var name = declaration.MetadataName ?? (declaration.ContainerMetadataName == null ? null : $"{declaration.ContainerMetadataName}.{declaration.Name}");
            if (name != null)
            {
                yield return RemoveArity(name.Replace('+', '.'));
            }
        }
    }

    private sealed record ProjectInfo(string? AssemblyName, string? ProjectFilePath, string? Directory, HashSet<string> Files, ProjectIndex? Index);

    private sealed class MatchContext
    {
        private readonly ChangeSet changeSet;
        private readonly ImpactAnalysisResult result;
        private readonly string? root;
        private readonly string[] otherRootSpellings;
        private readonly List<string> changedPaths;
        private readonly List<ProjectInfo> projects;
        private readonly HashSet<string> projectDirectories;
        private readonly Dictionary<string, string?> projectDirectoriesOfDirectories = new(PathComparer);
        private List<string>? repositoryProjectFiles;

        public MatchContext(ChangeSet changeSet, ImpactAnalysisResult result, CodeBaseIndex codeBaseIndex, string? rootDirectory)
        {
            this.changeSet = changeSet;
            this.result = result;
            this.root = rootDirectory == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));

            // The root may be given through a link, which git resolves, so the paths of the changes may be spelled with what it links to. They are all spelled as the root is.
            // The change source may tell how it spells the root, which also covers what links do not, such as a drive that subst made.
            this.otherRootSpellings = this.root == null
                ? []
                : new[] { GetRealPath(this.root), changeSet.RootDirectory == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(changeSet.RootDirectory)) }
                    .OfType<string>()
                    .Where(x => !PathComparer.Equals(x, this.root))
                    .Distinct(PathComparer)
                    .ToArray();
            this.changedPaths = changeSet.FileChanges.SelectMany(x => x is RenamedFile renamedFile ? new[] { renamedFile.OldPath, renamedFile.Path } : [x.Path]).Select(this.Normalize).Distinct(PathComparer).ToList();
            this.projects = codeBaseIndex.Projects.Select(this.CreateProjectInfo).ToList();

            // A changed project file marks a project directory too, also one that is deleted.
            this.projectDirectories = this.projects.Select(x => x.Directory)
                .Concat(this.changedPaths.Where(x => x.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase)).Select(Path.GetDirectoryName))
                .OfType<string>()
                .Select(Path.TrimEndingDirectorySeparator)
                .ToHashSet(PathComparer);
        }

        public string? MatchPath(string pattern)
        {
            if (this.root == null)
            {
                return null;
            }

            var regex = ToRegex(pattern);
            return this.changedPaths.Select(this.GetRelativePath).OfType<string>().FirstOrDefault(regex.IsMatch);
        }

        public (string Subject, string Project)? MatchProject(string pattern)
        {
            // A project is named by its assembly, its project file, or the path of its project file relative to the root of the repository, and a pattern with * or ? names those that match it.
            var normalizedPattern = pattern.Replace('\\', Separator);
            var isPath = normalizedPattern.Contains(Separator, StringComparison.Ordinal);
            var matchingProjects = HasWildcard(normalizedPattern) ? this.FindProjectsByPattern(normalizedPattern, isPath) : this.FindProjects(normalizedPattern, isPath);
            foreach (var project in matchingProjects)
            {
                // A changed declaration counts when it is one of the project, and not a member of it that a removal elsewhere affected, such as one that a removed override overrode.
                var projectName = project.AssemblyName ?? Path.GetFileNameWithoutExtension(project.ProjectFilePath) ?? pattern;
                if (project.AssemblyName != null && this.result.AffectedSymbols.FirstOrDefault(x => !x.IsPropagated && string.Equals(x.Symbol.Id.Assembly, project.AssemblyName, StringComparison.OrdinalIgnoreCase)) is { } affectedSymbol)
                {
                    return (this.Describe(affectedSymbol.FilePath), projectName);
                }

                if (this.changedPaths.FirstOrDefault(x => this.BelongsTo(x, project)) is { } path)
                {
                    return (this.Describe(path), projectName);
                }
            }

            return null;
        }

        public string? MatchNamespace(string pattern)
        {
            // A namespace matches the declarations in it and in the namespaces and types below it. A * stands for any characters, dots included.
            var isMatch = GetNamespacePredicate(pattern);
            foreach (var affectedSymbol in this.result.AffectedSymbols)
            {
                // A member that a removal elsewhere affected, such as one that a removed override overrode, did not change itself.
                var id = affectedSymbol.Symbol.Id;
                if (affectedSymbol.IsPropagated)
                {
                    continue;
                }

                if (id.Id.StartsWith(AssemblyIdPrefix, StringComparison.Ordinal))
                {
                    // A project without debug information, or a file without text, tells only that the assembly changed, once for all of its changed files.
                    // What changed is then read from the texts of each changed source file of the project.
                    var projectsOfAssembly = this.projects.Where(x => string.Equals(x.AssemblyName, id.Assembly, StringComparison.OrdinalIgnoreCase)).ToList();
                    var index = projectsOfAssembly.Select(x => x.Index).FirstOrDefault(x => x != null);
                    var filePaths = this.changedPaths.Where(x => x.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase) && projectsOfAssembly.Any(project => project.Files.Count > 0 ? project.Files.Contains(x) : this.BelongsTo(x, project)))
                        .Prepend(this.Normalize(affectedSymbol.FilePath))
                        .Where(x => x.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase))
                        .Distinct(PathComparer);
                    if (filePaths.SelectMany(x => this.GetChangedNames(x, index)).FirstOrDefault(isMatch) is { } changedName)
                    {
                        return changedName;
                    }

                    continue;
                }

                if (GetQualifiedName(id.Id) is { } qualifiedName && isMatch(qualifiedName))
                {
                    return qualifiedName;
                }
            }

            return null;
        }

        public string? MatchUnanalyzed()
        {
            return this.result.UnanalyzedChanges.Select(x => x.Path).FirstOrDefault(x => !x.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase)) is { } path ? this.Describe(path) : null;
        }

        private List<ProjectInfo> FindProjects(string normalizedPattern, bool isPath)
        {
            var name = !isPath && normalizedPattern.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase) ? normalizedPattern[..^ProjectFileExtension.Length] : normalizedPattern;
            var patternPath = isPath && this.root != null ? this.Normalize(Path.Combine(this.root, TrimRelativePrefix(normalizedPattern))) : null;
            if (isPath && patternPath == null)
            {
                return [];
            }

            // A project file name names a project file, and a name without an extension the assembly or the project file.
            var isProjectFileName = !isPath && name.Length != normalizedPattern.Length;
            var matchingProjects = this.projects
                .Where(x => patternPath != null
                    ? x.ProjectFilePath != null && PathComparer.Equals(x.ProjectFilePath, patternPath)
                    : (!isProjectFileName && string.Equals(x.AssemblyName, name, StringComparison.OrdinalIgnoreCase)) || (x.ProjectFilePath != null && string.Equals(Path.GetFileNameWithoutExtension(x.ProjectFilePath), name, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (this.root != null && (matchingProjects.Count == 0 || matchingProjects.All(x => x.ProjectFilePath == null)))
            {
                // A project that the tests do not reference, or whose project file the build output does not tell, is found in the repository.
                // One that the changes deleted is found by its project file among them.
                var projectFilePath = patternPath != null
                    ? (File.Exists(patternPath) || this.changedPaths.Contains(patternPath, PathComparer) ? patternPath : null)
                    : this.FindProjectFile(name);
                if (projectFilePath != null)
                {
                    var normalizedProjectFilePath = this.Normalize(projectFilePath);
                    var assemblyName = matchingProjects.Select(x => x.AssemblyName).FirstOrDefault();
                    matchingProjects.Add(new ProjectInfo(assemblyName, normalizedProjectFilePath, Path.GetDirectoryName(normalizedProjectFilePath), new HashSet<string>(PathComparer), null));
                }
            }

            return matchingProjects;
        }

        private List<ProjectInfo> FindProjectsByPattern(string normalizedPattern, bool isPath)
        {
            // A pattern with a / is a glob of the paths of project files relative to the root, as a path rule is.
            // Without one it matches the names of assemblies and project files, where * stands for any characters and ? for one; with .csproj, the names of project files only.
            Func<string, bool> isMatchingFile;
            Func<string?, bool> isMatchingAssembly;
            if (isPath)
            {
                if (this.root == null)
                {
                    return [];
                }

                var regex = ToRegex(normalizedPattern);
                isMatchingFile = x => this.GetRelativePath(x) is { } relativePath && regex.IsMatch(relativePath);
                isMatchingAssembly = _ => false;
            }
            else
            {
                var isProjectFileName = normalizedPattern.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase);
                var namePattern = isProjectFileName ? normalizedPattern[..^ProjectFileExtension.Length] : normalizedPattern;
                var regex = new Regex("^" + Regex.Escape(namePattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                isMatchingFile = x => regex.IsMatch(Path.GetFileNameWithoutExtension(x));
                isMatchingAssembly = x => !isProjectFileName && x != null && regex.IsMatch(x);
            }

            var matchingProjects = this.projects.Where(x => isMatchingAssembly(x.AssemblyName) || (x.ProjectFilePath != null && isMatchingFile(x.ProjectFilePath))).ToList();
            if (this.root != null)
            {
                // The projects that the tests do not reference are found in the repository, and deleted ones among the changes.
                var indexedProjectFilePaths = this.projects.Select(x => x.ProjectFilePath).OfType<string>().ToHashSet(PathComparer);
                var root = this.root;
                matchingProjects.AddRange(this.GetRepositoryProjectFiles()
                    .Concat(this.changedPaths.Where(x => x.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase)))
                    .Distinct(PathComparer)
                    .Where(x => !indexedProjectFilePaths.Contains(x) && !IsOutput(x, root) && isMatchingFile(x))
                    .Select(x => new ProjectInfo(null, x, Path.GetDirectoryName(x), new HashSet<string>(PathComparer), null)));
            }

            return matchingProjects;
        }

        private List<string> GetRepositoryProjectFiles()
        {
            // The project files of the repository are found once for all rules.
            return this.repositoryProjectFiles ??= this.root == null ? [] : EnumerateProjectFiles(this.root).Select(this.Normalize).ToList();
        }

        private ProjectInfo CreateProjectInfo(ProjectIndex index)
        {
            var projectFilePath = string.IsNullOrEmpty(index.ProjectFilePath) ? null : this.Normalize(index.ProjectFilePath);
            var files = index.Files.Select(x => x.Path).Where(Path.IsPathRooted).Select(this.Normalize).ToHashSet(PathComparer);
            return new ProjectInfo(index.AssemblyName, projectFilePath, projectFilePath == null ? null : Path.GetDirectoryName(projectFilePath), files, index);
        }

        private bool BelongsTo(string path, ProjectInfo project)
        {
            // A file is one of a project when the project compiles it, when it is the project file, or when the project's directory is the closest project directory above it.
            // A project file is only one of its own project, also when another project is in the same directory.
            if (path.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                return project.ProjectFilePath != null && PathComparer.Equals(path, project.ProjectFilePath);
            }

            return project.Files.Contains(path)
                || (project.Directory != null
                    && IsInDirectory(path, project.Directory)
                    && !IsOutput(path, project.Directory)
                    && PathComparer.Equals(this.GetProjectDirectory(path), Path.TrimEndingDirectorySeparator(project.Directory)));
        }

        private string? GetProjectDirectory(string path)
        {
            // A project file belongs to the project of its directory, and any other file to the project whose directory is the closest one above it.
            var directory = Path.GetDirectoryName(path);
            if (directory == null)
            {
                return null;
            }

            directory = Path.TrimEndingDirectorySeparator(directory);
            if (path.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                return directory;
            }

            if (this.projectDirectoriesOfDirectories.TryGetValue(directory, out var projectDirectory))
            {
                return projectDirectory;
            }

            var visited = new List<string>();
            for (var current = directory; current != null; current = Path.GetDirectoryName(current))
            {
                current = Path.TrimEndingDirectorySeparator(current);
                if (this.projectDirectoriesOfDirectories.TryGetValue(current, out projectDirectory))
                {
                    break;
                }

                // Above the root of the repository, only the directories of the projects of the code base are looked at, and not the file system.
                visited.Add(current);
                var isInRepository = this.root == null || PathComparer.Equals(current, this.root) || IsInDirectory(current, this.root);
                if (this.projectDirectories.Contains(current) || (isInRepository && HasProjectFile(current)))
                {
                    projectDirectory = current;
                    break;
                }
            }

            foreach (var visitedDirectory in visited)
            {
                this.projectDirectoriesOfDirectories[visitedDirectory] = projectDirectory;
            }

            return projectDirectory;
        }

        private string? FindProjectFile(string name)
        {
            // A deleted project file is found among the changes. A name that more than one has names none of them.
            var fileName = name + ProjectFileExtension;
            var projectFiles = this.GetRepositoryProjectFiles()
                .Concat(this.changedPaths.Where(x => x.EndsWith(ProjectFileExtension, StringComparison.OrdinalIgnoreCase)))
                .Where(x => string.Equals(Path.GetFileName(x), fileName, StringComparison.OrdinalIgnoreCase) && (this.root == null || !IsOutput(x, this.root)))
                .Distinct(PathComparer)
                .Take(2)
                .ToList();
            return projectFiles.Count == 1 ? projectFiles[0] : null;
        }

        private IEnumerable<string> GetChangedNames(string filePath, ProjectIndex? index)
        {
            var fileChanges = this.changeSet.FileChanges.Where(x => PathComparer.Equals(this.Normalize(x.Path), filePath)).Take(1).ToList();
            if (fileChanges.Count == 0)
            {
                return [];
            }

            var (oldText, text) = fileChanges[0] switch
            {
                AddedFile addedFile => (string.Empty, addedFile.Text),
                ModifiedFile modifiedFile => (modifiedFile.OldText, modifiedFile.Text),
                RenamedFile renamedFile => (renamedFile.OldText, renamedFile.Text),
                DeletedFile deletedFile => (deletedFile.OldText, string.Empty),
                null => (null, null),
            };

            try
            {
                // Without a text of its own, the file is as it is on disk.
                text ??= File.Exists(filePath) ? File.ReadAllText(filePath) : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                text = null;
            }

            return text == null ? [] : GetChangedDeclarationNames(oldText, text, GetParseOptions(index));
        }

        private string Normalize(string path)
        {
            var fullPath = Path.GetFullPath(path);
            if (this.root == null)
            {
                return fullPath;
            }

            foreach (var spelling in this.otherRootSpellings)
            {
                if (PathComparer.Equals(fullPath, spelling))
                {
                    return this.root;
                }

                if (IsInDirectory(fullPath, spelling))
                {
                    return Path.Join(this.root, Path.GetRelativePath(spelling, fullPath));
                }
            }

            return fullPath;
        }

        private string Describe(string path)
        {
            return this.GetRelativePath(this.Normalize(path)) ?? path;
        }

        private string? GetRelativePath(string path)
        {
            return this.root != null && IsInDirectory(path, this.root) ? Path.GetRelativePath(this.root, path).Replace(Path.DirectorySeparatorChar, Separator) : null;
        }
    }
}
