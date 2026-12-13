// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyIndexer.cs" company="Sundews">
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
using Mono.Cecil;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Indexes a project from its compiled assembly and the debug information that was built with it.
/// Nothing has to take part in the build for it, and no source is compiled: the assembly already says what refers to what.
/// What the compiler replaced by a value, such as a constant, is not in an assembly. An analysis finds what uses a changed constant in the sources.
/// <see cref="AssemblyCodeBaseLoader"/> indexes the projects of a directory, such as the output directory of a test project.
/// </summary>
public static class AssemblyIndexer
{
    private const string ProjectFilePattern = "*.csproj";
    private const string IntermediateDirectoryName = "obj";

    /// <summary>
    /// Creates the index of the project that the specified assembly was compiled from.
    /// </summary>
    /// <param name="assemblyFilePath">The path of the assembly. Its debug information is expected next to it or in it.</param>
    /// <param name="codeBaseAssemblyNames">The names of the assemblies of the projects that make up the code base. What the assembly uses of other assemblies is not indexed.</param>
    /// <param name="entryPointProviders">The providers of the entry points that the index contains.</param>
    /// <param name="searchDirectories">The directories in which the assemblies that the assembly references are looked for, besides its own directory.</param>
    /// <param name="projectFilePath">The path of the project file, if it is known. Without it the project file is taken to be the one in the directory above most of the source files.</param>
    /// <param name="sourceRoots">The directories that the build wrote other paths for in the debug information.</param>
    /// <param name="referencedAssemblyNames">The names of the assemblies of the projects that the project references, as far as a build says so.
    /// An assembly only refers to the assemblies it uses, and a project also depends on a project that it references without using it.</param>
    /// <returns>The index of the project.</returns>
    public static ProjectIndex Create(
        string assemblyFilePath,
        IEnumerable<string> codeBaseAssemblyNames,
        IEnumerable<IAssemblyEntryPointProvider> entryPointProviders,
        IEnumerable<string>? searchDirectories = null,
        string? projectFilePath = null,
        IEnumerable<SourceRoot>? sourceRoots = null,
        IEnumerable<string>? referencedAssemblyNames = null)
    {
        var fullPath = Path.GetFullPath(assemblyFilePath);
        var debugInformation = DebugInformation.ReadFor(fullPath).Map(sourceRoots ?? []);
        return Create(fullPath, debugInformation, codeBaseAssemblyNames, entryPointProviders, searchDirectories, projectFilePath, referencedAssemblyNames);
    }

    /// <summary>
    /// Creates the index of the project that the assembly in the specified stream was compiled from.
    /// </summary>
    /// <param name="assemblyStream">The stream of the assembly.</param>
    /// <param name="symbolsStream">The stream of the portable debug information of the assembly, if there is one.</param>
    /// <param name="assemblyResolver">Resolves the assemblies that the assembly references.</param>
    /// <param name="codeBaseAssemblyNames">The names of the assemblies of the projects that make up the code base.</param>
    /// <param name="entryPointProviders">The providers of the entry points that the index contains.</param>
    /// <param name="projectFilePath">The path of the project file, if it is known.</param>
    /// <param name="languageVersion">The C# language version of the project, for debug information that does not have it.</param>
    /// <param name="preprocessorSymbols">The preprocessor symbols of the project, for debug information that does not have them.</param>
    /// <param name="sourceRoots">The directories that the build wrote other paths for in the debug information.</param>
    /// <param name="referencedAssemblyNames">The names of the assemblies of the projects that the project references, as far as a build says so.</param>
    /// <returns>The index of the project.</returns>
    public static ProjectIndex Create(
        Stream assemblyStream,
        Stream? symbolsStream,
        IAssemblyResolver assemblyResolver,
        IEnumerable<string> codeBaseAssemblyNames,
        IEnumerable<IAssemblyEntryPointProvider> entryPointProviders,
        string? projectFilePath = null,
        string? languageVersion = null,
        IEnumerable<string>? preprocessorSymbols = null,
        IEnumerable<SourceRoot>? sourceRoots = null,
        IEnumerable<string>? referencedAssemblyNames = null)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(assemblyStream, new ReaderParameters { AssemblyResolver = assemblyResolver });
        var debugInformation = (symbolsStream == null ? DebugInformation.None : DebugInformation.Read(symbolsStream)).Map(sourceRoots ?? []);
        debugInformation = debugInformation with
        {
            LanguageVersion = debugInformation.LanguageVersion ?? languageVersion,
            PreprocessorSymbols = debugInformation.PreprocessorSymbols.IsEmpty && preprocessorSymbols != null ? preprocessorSymbols.ToImmutableArray() : debugInformation.PreprocessorSymbols,
        };

        return new AssemblyIndexBuilder(assembly, codeBaseAssemblyNames, referencedAssemblyNames).Build(entryPointProviders, debugInformation, projectFilePath);
    }

    /// <summary>
    /// Gets the types that the sources of the specified assembly declare, nested types included. They are the types that an index of the assembly has.
    /// The types the compiler made are left out: closures, state machines, anonymous types and their helpers, whose code is part of the member it was written in.
    /// An <see cref="IAssemblyEntryPointProvider"/> looks for its entry points in these types.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The types, each followed by the types that are nested in it.</returns>
    public static IEnumerable<TypeDefinition> GetDeclaredTypes(AssemblyDefinition assembly)
    {
        return GetDeclaredTypes(assembly.MainModule.Types);
    }

    /// <summary>
    /// Finds the project file of an assembly from the source files that its debug information names: the one above most of them.
    /// </summary>
    /// <param name="documents">The paths of the source files.</param>
    /// <returns>The path of the project file, or <c>null</c> when none is found.</returns>
    public static string? FindProjectFile(ImmutableArray<string> documents)
    {
        // An assembly does not say which project it was built from. It is taken to be the one above most of its source files.
        var projectFilesByDirectory = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        return documents
            .Where(x => Path.IsPathRooted(x) && !x.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains(IntermediateDirectoryName, StringComparer.OrdinalIgnoreCase))
            .Select(x => FindProjectFile(Path.GetDirectoryName(x), projectFilesByDirectory))
            .Where(x => x != null)
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => x.Count())
            .FirstOrDefault()?.Key;
    }

    /// <summary>
    /// Creates the index of the project that the specified assembly was compiled from, with the debug information that was read for it already.
    /// </summary>
    /// <param name="assemblyFilePath">The full path of the assembly.</param>
    /// <param name="debugInformation">The debug information of the assembly, with the paths of its source files as they are on disk.</param>
    /// <param name="codeBaseAssemblyNames">The names of the assemblies of the projects that make up the code base.</param>
    /// <param name="entryPointProviders">The providers of the entry points that the index contains.</param>
    /// <param name="searchDirectories">The directories in which the assemblies that the assembly references are looked for, besides its own directory.</param>
    /// <param name="projectFilePath">The path of the project file, if it is known.</param>
    /// <param name="referencedAssemblyNames">The names of the assemblies of the projects that the project references, as far as a build says so.</param>
    /// <returns>The index of the project.</returns>
    internal static ProjectIndex Create(
        string assemblyFilePath,
        DebugInformation debugInformation,
        IEnumerable<string> codeBaseAssemblyNames,
        IEnumerable<IAssemblyEntryPointProvider> entryPointProviders,
        IEnumerable<string>? searchDirectories,
        string? projectFilePath,
        IEnumerable<string>? referencedAssemblyNames)
    {
        using var assemblyResolver = new DefaultAssemblyResolver();
        assemblyResolver.AddSearchDirectory(Path.GetDirectoryName(assemblyFilePath));
        foreach (var searchDirectory in searchDirectories ?? [])
        {
            assemblyResolver.AddSearchDirectory(searchDirectory);
        }

        // The interfaces of the framework are looked up to tell which members implement them.
        assemblyResolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
        using var assembly = AssemblyDefinition.ReadAssembly(assemblyFilePath, new ReaderParameters { AssemblyResolver = assemblyResolver });
        return new AssemblyIndexBuilder(assembly, codeBaseAssemblyNames, referencedAssemblyNames).Build(entryPointProviders, debugInformation, projectFilePath ?? FindProjectFile(debugInformation.Documents));
    }

    private static IEnumerable<TypeDefinition> GetDeclaredTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var type in types)
        {
            if (GeneratedCode.IsGeneratedType(type))
            {
                continue;
            }

            yield return type;
            foreach (var nestedType in GetDeclaredTypes(type.NestedTypes))
            {
                yield return nestedType;
            }
        }
    }

    private static string? FindProjectFile(string? directory, Dictionary<string, string?> projectFilesByDirectory)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        if (projectFilesByDirectory.TryGetValue(directory, out var projectFile))
        {
            return projectFile;
        }

        var projectFiles = Directory.Exists(directory) ? Directory.GetFiles(directory, ProjectFilePattern) : [];
        projectFile = projectFiles.Length switch
        {
            0 => FindProjectFile(Path.GetDirectoryName(directory), projectFilesByDirectory),
            1 => projectFiles[0],
            _ => null,
        };
        projectFilesByDirectory[directory] = projectFile;
        return projectFile;
    }
}
