// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ChangeResolver.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Finds the symbols that the changes of files affect directly.
/// It compares the declarations of the two versions of a file and not their lines: a declaration is changed when its tokens are.
/// So a change of whitespace, comments or formatting affects nothing, and neither does it matter where in the file a declaration is.
/// The exception is a member of an enum that is declared without a value: where it is in the enum gives it its value, so it is changed when that gives it another one.
/// The symbol of a declaration comes from the index of the project, so no code is compiled to find it.
/// </summary>
internal sealed class ChangeResolver
{
    private const string SourceFileExtension = ".cs";

    private readonly CodeBaseModel model;
    private readonly NamedDeclarationFinder namedDeclarationFinder;
    private readonly ISourceTextProvider sourceTexts;
    private readonly Dictionary<string, List<ProjectSource>> sourcesByFilePath = new(Paths.Comparer);
    private readonly Dictionary<string, List<ProjectSource>> sourcesByProjectFilePath = new(Paths.Comparer);
    private readonly List<(string Directory, ProjectSource Source)> projectDirectories = new();
    private readonly HashSet<ProjectSource> sourcesWithoutFiles = new();
    private readonly List<ResolvedChange> changes = new();
    private readonly Dictionary<int, int> changeIndexesByNode = new();
    private readonly List<FileChange> unanalyzedChanges = new();
    private readonly List<ChangedConstant> changedConstants = new();

    public ChangeResolver(CodeBaseModel model, NamedDeclarationFinder namedDeclarationFinder, ISourceTextProvider sourceTexts)
    {
        this.model = model;
        this.namedDeclarationFinder = namedDeclarationFinder;
        this.sourceTexts = sourceTexts;
        foreach (var source in model.Sources)
        {
            var hasFiles = false;
            foreach (var filePath in source.FilePaths)
            {
                // What a source generator adds has a name, but no file that can change.
                if (Path.IsPathRooted(filePath))
                {
                    hasFiles = true;
                    var sourcesOfFile = GetOrAdd(this.sourcesByFilePath, Path.GetFullPath(filePath));
                    if (!sourcesOfFile.Contains(source))
                    {
                        sourcesOfFile.Add(source);
                    }
                }
            }

            if (!hasFiles)
            {
                this.sourcesWithoutFiles.Add(source);
            }

            if (!string.IsNullOrEmpty(source.ProjectFilePath))
            {
                var projectFilePath = Path.GetFullPath(source.ProjectFilePath);
                GetOrAdd(this.sourcesByProjectFilePath, projectFilePath).Add(source);
                this.projectDirectories.Add((Path.GetDirectoryName(projectFilePath) + Path.DirectorySeparatorChar, source));
            }
        }
    }

    /// <summary>
    /// Finds the nodes that the specified changes affect.
    /// </summary>
    /// <param name="changeSet">The change set.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The affected nodes, the changes that could not be related to the code base, and the affected constants whose uses the indexes do not know.</returns>
    public (IReadOnlyList<ResolvedChange> Changes, IReadOnlyList<FileChange> UnanalyzedChanges, IReadOnlyList<ChangedConstant> ChangedConstants) Resolve(ChangeSet changeSet, CancellationToken cancellationToken)
    {
        foreach (var fileChange in changeSet.FileChanges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isAnalyzed = fileChange switch
            {
                AddedFile addedFile => this.ResolveFile(addedFile.Path, string.Empty, addedFile.Text, cancellationToken),
                ModifiedFile modifiedFile => this.ResolveFile(modifiedFile.Path, modifiedFile.OldText, modifiedFile.Text, cancellationToken),
                RenamedFile renamedFile => this.ResolveFile(renamedFile.Path, renamedFile.OldText, renamedFile.Text, cancellationToken),
                DeletedFile deletedFile => this.ResolveDeletedFile(deletedFile.Path, deletedFile.OldText, cancellationToken),
            };

            if (!isAnalyzed)
            {
                this.unanalyzedChanges.Add(fileChange);
            }
        }

        return (this.changes, this.unanalyzedChanges, this.changedConstants);
    }

    private static List<ProjectSource> GetOrAdd(Dictionary<string, List<ProjectSource>> dictionary, string key)
    {
        if (!dictionary.TryGetValue(key, out var items))
        {
            items = new List<ProjectSource>();
            dictionary.Add(key, items);
        }

        return items;
    }

    private static Dictionary<string, SourceDeclaration> GetDeclarations(string text, ProjectSource source, CancellationToken cancellationToken)
    {
        // The text is parsed the way the project parses the file, so that code that a directive disables for the project is not compared.
        // The using directives of a file declare no symbol, so they are left out: a change of them alone affects none.
        return SourceDeclaration.Parse(text, source.ParseOptions, cancellationToken).Where(x => x.Kind != DeclarationKind.UsingDirectives).ToDictionary(x => x.Key);
    }

    private bool ResolveFile(string path, string? oldText, string? text, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path);
        if (this.sourcesByFilePath.TryGetValue(fullPath, out var sources))
        {
            // A file can be part of several projects: a project for each target framework, and projects that link to the file.
            foreach (var source in sources)
            {
                this.ResolveSourceFile(source, fullPath, path, oldText, text, cancellationToken);
            }

            return true;
        }

        if (this.sourcesByProjectFilePath.TryGetValue(fullPath, out var projects))
        {
            // What a change of a project file means for the code is not known, so the project is affected as a whole.
            foreach (var project in projects)
            {
                this.AddChange(this.model.GetAssemblyNode(project.AssemblyName), SymbolChangeKind.Modified, path);
            }

            return true;
        }

        return this.ResolveFileOfProjectWithoutFiles(fullPath, path);
    }

    private bool ResolveFileOfProjectWithoutFiles(string fullPath, string path)
    {
        // A project whose assembly has no debug information does not say which files it was compiled from.
        // A source file in its directory is taken to be one of them, and what it declares is not known, so the project is affected as a whole.
        if (this.sourcesWithoutFiles.Count == 0 || !fullPath.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var sourcesOfDirectory = this.GetSourcesOfDirectory(fullPath).Where(this.sourcesWithoutFiles.Contains).ToList();
        foreach (var source in sourcesOfDirectory)
        {
            this.AddChange(this.model.GetAssemblyNode(source.AssemblyName), SymbolChangeKind.Modified, path);
        }

        return sourcesOfDirectory.Count > 0;
    }

    private List<ProjectSource> GetSourcesOfDirectory(string fullPath)
    {
        // A file belongs to the project whose directory is the closest one above it.
        var sourcesOfDirectory = this.projectDirectories.Where(x => fullPath.StartsWith(x.Directory, Paths.Comparison)).ToList();
        return sourcesOfDirectory.Count == 0
            ? []
            : sourcesOfDirectory.Where(x => x.Directory.Length == sourcesOfDirectory.Max(y => y.Directory.Length)).Select(x => x.Source).ToList();
    }

    private void ResolveSourceFile(ProjectSource source, string fullPath, string path, string? oldText, string? text, CancellationToken cancellationToken)
    {
        var project = this.model.GetMergedProject(source, cancellationToken);
        if (!project.Files.TryGetValue(fullPath, out var file))
        {
            return;
        }

        if (!file.HasDeclarations)
        {
            this.ResolveSourceFileByName(source, project, fullPath, path, oldText, text, cancellationToken);
            return;
        }

        if (oldText == null)
        {
            // Without the previous text there is nothing to compare to, so everything the file declares is considered changed.
            foreach (var declaration in file.File.Declarations)
            {
                this.AddChange(project.GetNode(declaration.Symbol), SymbolChangeKind.Modified, path);
            }

            return;
        }

        // Without a text of its own, the file is as it was when the project was indexed.
        var oldDeclarations = GetDeclarations(oldText, source, cancellationToken);
        var newDeclarations = text == null ? file.SourceDeclarations : GetDeclarations(text, source, cancellationToken);

        // The changes come in the order added, modified, removed.
        foreach (var change in DeclarationChange.Compare(oldDeclarations.Values, newDeclarations.Values))
        {
            if (change is RemovedDeclaration removed)
            {
                this.ResolveRemoved(removed.Declaration, file, project, path, cancellationToken);
            }
            else if (file.DeclarationsByKey.TryGetValue(change.Declaration.Key, out var indexedDeclaration))
            {
                this.AddChange(project.GetNode(indexedDeclaration.Symbol), change is AddedDeclaration ? SymbolChangeKind.Added : SymbolChangeKind.Modified, path);
            }
            else
            {
                // The change is not the latest one and the declaration has been removed or renamed since: what is left of it is the type that contained it.
                this.AddChange(this.FindContainerType(change.Declaration, file, project), SymbolChangeKind.Modified, path);
            }
        }
    }

    private void ResolveSourceFileByName(ProjectSource source, MergedProject project, string fullPath, string path, string? oldText, string? text, CancellationToken cancellationToken)
    {
        // An index that was read from an assembly knows the symbols of the assembly, but not which declaration of a file declares which of them.
        // What a declaration declares is then found by its names: a type by its metadata name, and a member by its name in its type.
        // Without a text of its own, the file is as it is on disk, which is what the assembly was compiled from.
        text ??= this.sourceTexts.GetText(fullPath);
        if (text == null)
        {
            this.AddChange(project.AssemblyNode, SymbolChangeKind.Modified, path);
            return;
        }

        var newDeclarations = GetDeclarations(text, source, cancellationToken);
        if (oldText == null)
        {
            foreach (var declaration in newDeclarations.Values)
            {
                this.AddChangeByName(declaration, project, SymbolChangeKind.Modified, path);
            }

            return;
        }

        foreach (var change in DeclarationChange.Compare(GetDeclarations(oldText, source, cancellationToken).Values, newDeclarations.Values))
        {
            if (change is RemovedDeclaration removed)
            {
                this.ResolveRemoved(removed.Declaration, null, project, path, cancellationToken);
            }
            else
            {
                this.AddChangeByName(change.Declaration, project, change is AddedDeclaration ? SymbolChangeKind.Added : SymbolChangeKind.Modified, path);
            }
        }
    }

    private void AddChangeByName(SourceDeclaration declaration, MergedProject project, SymbolChangeKind kind, string path)
    {
        var (nodes, isExact) = this.namedDeclarationFinder.Find(declaration, project);
        foreach (var node in nodes)
        {
            this.AddChange(node, isExact ? kind : SymbolChangeKind.Modified, path);
        }

        if (declaration.IsConstant)
        {
            this.AddChangedConstant(declaration, project, nodes);
        }
    }

    private void AddChangedConstant(SourceDeclaration declaration, MergedProject project, IReadOnlyList<int> nodes)
    {
        // The compiler replaces a constant by its value wherever it is used, so an assembly does not say what uses it. That is found in the sources afterwards.
        if (ChangedConstant.TryCreate(declaration, project, this.namedDeclarationFinder, nodes) is { } changedConstant)
        {
            this.changedConstants.Add(changedConstant);
        }
    }

    private bool ResolveDeletedFile(string path, string? oldText, CancellationToken cancellationToken)
    {
        if (oldText == null || !path.EndsWith(SourceFileExtension, StringComparison.OrdinalIgnoreCase))
        {
            // What the file declared is not known, and neither is whether it was a source file at all. A file that is not a C# source declares nothing.
            return false;
        }

        // The file is not part of the code base anymore, so the project it belonged to is found by where the file was.
        var fullPath = Path.GetFullPath(path);
        var sourcesOfDirectory = this.GetSourcesOfDirectory(fullPath);
        var isInProjectDirectory = sourcesOfDirectory.Count > 0;
        var sources = isInProjectDirectory
            ? sourcesOfDirectory
            : this.projectDirectories.Count == 0 ? this.model.Sources.ToList() : [];
        var changeCount = this.changes.Count;
        foreach (var source in sources)
        {
            var project = this.model.GetMergedProject(source, cancellationToken);
            foreach (var removedDeclaration in GetDeclarations(oldText, source, cancellationToken).Values)
            {
                this.ResolveRemoved(removedDeclaration, null, project, path, cancellationToken);
            }
        }

        return isInProjectDirectory || this.changes.Count > changeCount;
    }

    private void ResolveRemoved(SourceDeclaration removedDeclaration, MergedFile? file, MergedProject project, string path, CancellationToken cancellationToken)
    {
        switch (removedDeclaration.Kind)
        {
            case DeclarationKind.TopLevelStatements:
                return;
            case DeclarationKind.AssemblyAttributes:
                this.AddChange(project.AssemblyNode, SymbolChangeKind.Modified, path);
                return;
            case DeclarationKind.Type:
                // A type that still is declared, in another part or in another file, has changed. One that is gone can only be missed by code that changed as well.
                var removedType = removedDeclaration.MetadataName == null ? CodeBaseModel.NoNode : this.model.GetDeclaredType(project.Source.AssemblyName, removedDeclaration.MetadataName);
                if (removedType != CodeBaseModel.NoNode)
                {
                    this.AddChange(removedType, SymbolChangeKind.Modified, path);
                }
                else if (!removedDeclaration.IsPrivate)
                {
                    this.AddChange(this.FindContainerType(removedDeclaration, file, project), SymbolChangeKind.Modified, path);
                }

                return;
        }

        var containerType = this.FindContainerType(removedDeclaration, file, project);
        if (containerType == CodeBaseModel.NoNode)
        {
            return;
        }

        // Code that used the removed member has changed as well, or it compiles because it now uses something else:
        // another overload, or the member of a base type that the removed member overrode or hid. So the members of that name are affected.
        // Only the type itself can use a private member, so its removal changes nothing for the code outside of the type.
        var hasName = removedDeclaration.Kind is DeclarationKind.Method or DeclarationKind.Property or DeclarationKind.Event or DeclarationKind.Field;
        if (!hasName || !removedDeclaration.IsPrivate)
        {
            this.AddChange(containerType, SymbolChangeKind.Modified, path);
        }

        if (!hasName)
        {
            return;
        }

        if (removedDeclaration is { IsConstant: true, IsPrivate: false } && !project.Source.HasFileDeclarations)
        {
            // Code that named the removed constant through its type may now get the constant of that name of a base type, which an assembly does not tell.
            this.AddChangedConstant(removedDeclaration, project, [containerType]);
        }

        foreach (var member in this.model.GetDeclaredMembers(containerType, removedDeclaration.Name))
        {
            this.AddChange(member, SymbolChangeKind.Modified, path);
        }

        if (removedDeclaration.IsPrivate)
        {
            return;
        }

        // What a base type or an interface declares is known from the project that declares it.
        for (var baseType = this.model.GetBaseType(containerType); baseType != CodeBaseModel.NoNode; baseType = this.model.GetBaseType(baseType))
        {
            this.model.EnsureDeclarationsAreIndexed(this.model.GetId(baseType).Assembly, cancellationToken);
            foreach (var member in this.model.GetDeclaredMembers(baseType, removedDeclaration.Name))
            {
                if (this.model.IsOverridable(member))
                {
                    this.AddChange(member, SymbolChangeKind.Modified, path, true);
                }
            }
        }

        foreach (var @interface in this.model.GetInterfaces(containerType))
        {
            this.model.EnsureDeclarationsAreIndexed(this.model.GetId(@interface).Assembly, cancellationToken);
            foreach (var member in this.model.GetDeclaredMembers(@interface, removedDeclaration.Name))
            {
                this.AddChange(member, SymbolChangeKind.Modified, path, true);
            }
        }
    }

    private int FindContainerType(SourceDeclaration declaration, MergedFile? file, MergedProject project)
    {
        if (file != null && declaration.ContainerKey != null && file.DeclarationsByKey.TryGetValue(declaration.ContainerKey, out var containerDeclaration))
        {
            var container = project.GetNode(containerDeclaration.Symbol);
            return container != CodeBaseModel.NoNode && this.model.IsType(container) ? container : CodeBaseModel.NoNode;
        }

        return declaration.ContainerMetadataName == null ? CodeBaseModel.NoNode : this.model.GetDeclaredType(project.Source.AssemblyName, declaration.ContainerMetadataName);
    }

    private void AddChange(int node, SymbolChangeKind kind, string path, bool isPropagated = false)
    {
        if (node == CodeBaseModel.NoNode)
        {
            return;
        }

        if (!this.changeIndexesByNode.TryGetValue(node, out var index))
        {
            this.changeIndexesByNode.Add(node, this.changes.Count);
            this.changes.Add(new ResolvedChange(node, kind, path, isPropagated));
        }
        else if (!isPropagated && this.changes[index].IsPropagated)
        {
            // A node that a removal elsewhere affected has changed itself too, which is what its change is.
            this.changes[index] = new ResolvedChange(node, kind, path);
        }
    }
}
