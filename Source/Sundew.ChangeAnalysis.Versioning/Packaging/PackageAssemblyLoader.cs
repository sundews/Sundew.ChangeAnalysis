// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PackageAssemblyLoader.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Packaging;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NuGet.Frameworks;

/// <summary>
/// Reads the assemblies of a package for a framework as Roslyn symbols, together with the assemblies of the packages it depends on, so that their types are known.
/// The framework itself is the one that the comparison runs on: a type that only a newer framework has is compared by its name.
/// </summary>
internal sealed class PackageAssemblyLoader
{
    private static readonly FrameworkReducer FrameworkReducer = new();
    private static readonly CSharpCompilationOptions CompilationOptions = new(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All);
    private static readonly Lazy<ImmutableArray<(string Name, MetadataReference Reference)>> FrameworkReferences = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => (Path.GetFileNameWithoutExtension(x), (MetadataReference)MetadataReference.CreateFromFile(x)))
            .ToImmutableArray());

    private readonly Package package;
    private readonly IReadOnlyList<IPackageSource> sources;
    private readonly List<string> notes;
    private readonly Dictionary<NuGetFramework, LoadedFramework> loadedFrameworks = [];
    private readonly Dictionary<string, Package?> foundPackages = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="PackageAssemblyLoader"/> class.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="sources">Where the dependencies of the package are looked for.</param>
    /// <param name="notes">Gets what could not be read.</param>
    public PackageAssemblyLoader(Package package, IReadOnlyList<IPackageSource> sources, List<string> notes)
    {
        this.package = package;
        this.sources = sources;
        this.notes = notes;
    }

    /// <summary>
    /// Gets the dependencies of the package for code that targets a framework: those of the nearest group.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="framework">The framework of the code.</param>
    /// <returns>The dependencies.</returns>
    public static IReadOnlyList<PackageDependency> GetDependencies(Package package, NuGetFramework framework)
    {
        var nearest = FrameworkReducer.GetNearest(framework, package.DependencyGroups.Select(x => x.Framework));
        return nearest == null ? [] : package.DependencyGroups.First(x => x.Framework == nearest).Dependencies;
    }

    /// <summary>
    /// Gets the framework of a package whose assemblies code that targets a framework compiles against.
    /// </summary>
    /// <param name="package">The package.</param>
    /// <param name="framework">The framework of the code.</param>
    /// <returns>The framework of the package, or <c>null</c> when none is compatible.</returns>
    public static PackageFramework? GetNearest(Package package, NuGetFramework framework)
    {
        var nearest = FrameworkReducer.GetNearest(framework, package.Frameworks.Select(x => x.Framework));
        return nearest == null ? null : package.Frameworks.First(x => x.Framework == nearest);
    }

    /// <summary>
    /// Reads the assemblies of a framework of the package.
    /// </summary>
    /// <param name="framework">The framework, which is one of the package.</param>
    /// <returns>The assemblies and the names of the assemblies of each dependency.</returns>
    public LoadedFramework Load(NuGetFramework framework)
    {
        if (this.loadedFrameworks.TryGetValue(framework, out var loadedFramework))
        {
            return loadedFramework;
        }

        var packageFramework = this.package.Frameworks.First(x => x.Framework == framework);
        var packageAssemblies = packageFramework.Assemblies;
        var ownNames = new HashSet<string>(packageAssemblies.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var dependencyAssemblyNames = new Dictionary<string, ISet<string>>(StringComparer.OrdinalIgnoreCase);

        // The assemblies that the package was compiled against come first, such as those of the projects that a package that was compiled from its project references.
        var dependencyAssemblies = packageFramework.ReferencedAssemblies.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { this.package.Id };
        var queue = new Queue<Package>();
        foreach (var dependency in GetDependencies(this.package, framework).Where(x => x.Kind == PackageDependencyKind.Package))
        {
            // A package that is not found is assumed to have one assembly of its name, which is the convention.
            var found = visited.Add(dependency.Id) ? this.Find(dependency) : null;
            var assemblies = found == null ? null : GetNearest(found, framework)?.Assemblies;
            dependencyAssemblyNames[dependency.Id] = new HashSet<string>(assemblies?.Select(x => x.Name) ?? [dependency.Id], StringComparer.OrdinalIgnoreCase);
            if (found != null)
            {
                queue.Enqueue(found);
            }
        }

        // The dependencies of the dependencies have the types that the types of the dependencies derive from.
        while (queue.TryDequeue(out var dependencyPackage))
        {
            foreach (var assembly in GetNearest(dependencyPackage, framework)?.Assemblies ?? [])
            {
                dependencyAssemblies.TryAdd(assembly.Name, assembly);
            }

            foreach (var dependency in GetDependencies(dependencyPackage, framework).Where(x => x.Kind == PackageDependencyKind.Package && visited.Add(x.Id)))
            {
                if (this.Find(dependency) is { } found)
                {
                    queue.Enqueue(found);
                }
            }
        }

        var frameworkReferences = FrameworkReferences.Value;
        var frameworkNames = new HashSet<string>(frameworkReferences.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var ownReferences = packageAssemblies.Select(x => (Assembly: x, Reference: (MetadataReference)MetadataReference.CreateFromImage(x.Image, filePath: x.Path))).ToList();
        var references = frameworkReferences.Where(x => !ownNames.Contains(x.Name)).Select(x => x.Reference)
            .Concat(dependencyAssemblies.Values.Where(x => !ownNames.Contains(x.Name) && !frameworkNames.Contains(x.Name)).Select(x => MetadataReference.CreateFromImage(x.Image, filePath: x.Path)))
            .Concat(ownReferences.Select(x => x.Reference));
        var compilation = CSharpCompilation.Create("Sundew.ChangeAnalysis.Versioning.Comparison", [], references, CompilationOptions);
        var assemblySymbols = new Dictionary<string, IAssemblySymbol>(StringComparer.OrdinalIgnoreCase);
        foreach (var (assembly, reference) in ownReferences)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assemblySymbol)
            {
                assemblySymbols[assembly.FileName] = assemblySymbol;
            }
            else
            {
                this.notes.Add($"The assembly '{assembly.Path}' of {this.package} could not be read, so its API was not compared.");
            }
        }

        loadedFramework = new LoadedFramework(assemblySymbols, dependencyAssemblyNames);
        this.loadedFrameworks.Add(framework, loadedFramework);
        return loadedFramework;
    }

    private Package? Find(PackageDependency dependency)
    {
        var key = dependency.Id + " " + dependency.Versions;
        if (!this.foundPackages.TryGetValue(key, out var found))
        {
            found = this.sources.Select(x => x.Find(dependency.Id, dependency.VersionRange ?? NuGet.Versioning.VersionRange.All)).FirstOrDefault(x => x != null);
            this.foundPackages.Add(key, found);
        }

        return found;
    }

    /// <summary>
    /// The assemblies of a framework of a package.
    /// </summary>
    /// <param name="Assemblies">The assemblies by their file names.</param>
    /// <param name="DependencyAssemblyNames">The names of the assemblies of each direct dependency, by the id of the dependency.</param>
    public sealed record LoadedFramework(IReadOnlyDictionary<string, IAssemblySymbol> Assemblies, IReadOnlyDictionary<string, ISet<string>> DependencyAssemblyNames);
}
