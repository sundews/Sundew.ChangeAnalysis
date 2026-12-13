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
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Loads a code base from the assemblies that a build compiled its projects to, so that it can be analyzed without compiling anything and without anything taking part in the build.
/// The assemblies are those of a directory, such as the output directory of a test project: the build puts the assembly of the project there, those of the projects it references and their debug information.
/// The projects are found with <see cref="BuildOutputReader"/>.
/// </summary>
public static class AssemblyCodeBaseLoader
{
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
        var isFound = options.Projects.IsEmpty;
        var buildOutput = isFound
            ? options.BuildOutput ?? BuildOutputReader.FindProjects(fullPath, options.SourceRoots, options.RootAssemblyName)
            : BuildOutputReader.GetProjects(fullPath, options.Projects.Select(x => (x.AssemblyName, x.ProjectFilePath)), options.SourceRoots, options.RootAssemblyName);
        var projects = buildOutput.Projects;
        var rootAssemblyName = buildOutput.RootAssemblyName;
        if (projects.Count == 0)
        {
            return R.Error(AssemblyLoadError._NoProjects(fullPath));
        }

        var diagnostics = projects.Select(x => Describe(x, fullPath, isFound)).OfType<string>().ToList();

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

    private static (ProjectIndex? Index, AssemblyLoadError? Error) CreateIndex(BuildOutputProject project, string[] assemblyNames, IAssemblyEntryPointProvider[] entryPointProviders, string directory, bool isRoot)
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

    private static string? Describe(BuildOutputProject project, string directory, bool isFound)
    {
        if (project.SourceFiles == SourceFilesStatus.Known)
        {
            return null;
        }

        // A project that was asked for is named the way it was asked for, which is the name of its file.
        var name = isFound || project.AssemblyFilePath == null ? project.AssemblyName : Path.GetFileNameWithoutExtension(project.AssemblyFilePath);
        var consequence = project.ProjectFilePath == null
            ? "what a change of its source files impacts is not known"
            : "a change of a source file in the directory of the project impacts the project as a whole";
        var reason = project.SourceFiles switch
        {
            SourceFilesStatus.NoAssembly => $"is not in '{directory}'",
            SourceFilesStatus.NoDebugInformation => "has no debug information",
            _ => "has debug information that names no source file that exists",
        };

        return $"The assembly of the project {name} {reason}, so {consequence}.";
    }
}
