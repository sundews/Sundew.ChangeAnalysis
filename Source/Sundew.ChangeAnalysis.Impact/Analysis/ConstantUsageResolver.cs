// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ConstantUsageResolver.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Finds what uses the constants that changes affect, for the projects whose indexes were read from assemblies.
/// The compiler replaces a constant by its value wherever it is used, so an assembly does not say what uses it. The sources do.
/// A declaration uses a constant when it writes its name qualified with the type that declares it, with a type that derives from that one or with an alias of one of them.
/// It also does when it writes the name on its own where the constant is known by it: in the type itself, in a type that derives from it, in a type inside of those,
/// and where a using directive imports the static members of the type.
/// A member of an enum that is declared without a value uses the member it counts on from, without writing its name.
/// A name does not tell everything that a compiler knows, so more may be found than what uses the constant, but nothing that does is left out.
/// </summary>
internal sealed class ConstantUsageResolver
{
    private const string GlobalUsing = "global using";

    private readonly CodeBaseModel model;
    private readonly NamedDeclarationFinder namedDeclarationFinder;
    private readonly ISourceTextProvider sourceTexts;
    private readonly Dictionary<string, string?> texts = new(Paths.Comparer);

    public ConstantUsageResolver(CodeBaseModel model, NamedDeclarationFinder namedDeclarationFinder, ISourceTextProvider sourceTexts)
    {
        this.model = model;
        this.namedDeclarationFinder = namedDeclarationFinder;
        this.sourceTexts = sourceTexts;
    }

    /// <summary>
    /// Adds the dependencies on the specified constants to the model of the code base: of what uses them, and of what uses the constants that are computed from them.
    /// </summary>
    /// <param name="changedConstants">The constants that the changes affect.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void AddUsages(IReadOnlyList<ChangedConstant> changedConstants, CancellationToken cancellationToken)
    {
        var knownConstants = new HashSet<(int Type, string Name)>();
        var constants = changedConstants.Where(x => knownConstants.Add((x.Type, x.Name))).ToList();
        while (constants.Count > 0)
        {
            // Only a project that references the project of a constant can use it. What derives from the type of a constant is known once those projects are part of the model.
            var constantsOfSources = this.model.Sources
                .Where(x => !x.HasFileDeclarations)
                .Select(x => (Source: x, Constants: constants.Where(constant => constant.AssemblyName == x.AssemblyName || x.References(constant.AssemblyName)).ToList()))
                .Where(x => x.Constants.Count > 0)
                .Select(x => (Project: this.model.GetMergedProject(x.Source, cancellationToken), x.Constants))
                .ToList();
            var typeNames = constants.ToDictionary(x => x, this.GetTypeNames);

            // A constant that uses a changed constant has another value as well, which is not in the assemblies either.
            var constantsThatUseThem = new List<ChangedConstant>();
            foreach (var (project, constantsOfSource) in constantsOfSources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                this.AddUsages(project, constantsOfSource, typeNames, constantsThatUseThem, cancellationToken);
            }

            constants = constantsThatUseThem.Where(x => knownConstants.Add((x.Type, x.Name))).ToList();
        }
    }

    private HashSet<string> GetTypeNames(ChangedConstant constant)
    {
        // A constant can be reached through the name of a type that derives from the one that declares it.
        var typeNames = new HashSet<string>(StringComparer.Ordinal) { constant.TypeName };
        foreach (var type in this.model.GetDeclaredTypes())
        {
            for (var baseType = this.model.GetBaseType(type); baseType != CodeBaseModel.NoNode; baseType = this.model.GetBaseType(baseType))
            {
                if (baseType == constant.Type)
                {
                    typeNames.Add(this.model.GetWrittenName(type));
                    break;
                }
            }
        }

        return typeNames;
    }

    private void AddUsages(
        MergedProject project,
        List<ChangedConstant> constants,
        Dictionary<ChangedConstant, HashSet<string>> typeNames,
        List<ChangedConstant> constantsThatUseThem,
        CancellationToken cancellationToken)
    {
        // Most files write none of the names, which is told without parsing them.
        var source = project.Source;
        var names = constants.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var globalImports = new List<ImportedName>();
        var files = new List<string>();
        var hasAllFiles = true;
        foreach (var filePath in project.Files.Keys)
        {
            var text = this.GetText(filePath);
            if (text == null)
            {
                hasAllFiles = false;
                continue;
            }

            if (text.Contains(GlobalUsing, StringComparison.Ordinal))
            {
                globalImports.AddRange(SourceIdentifiers.Find(text, source.ParseOptions, [], cancellationToken).Imports.Where(x => x.IsGlobal));
            }

            if (names.Any(x => text.Contains(x, StringComparison.Ordinal)))
            {
                files.Add(text);
            }
        }

        if (!hasAllFiles)
        {
            // What a file that cannot be read uses is not known. A constant is part of its type, so it is taken to be used by whatever uses the type.
            foreach (var constant in constants)
            {
                foreach (var constantNode in constant.Nodes)
                {
                    this.model.AddDependency(constant.Type, constantNode, DependencyKind.Member);
                }
            }
        }

        foreach (var text in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceIdentifiers = SourceIdentifiers.Find(text, source.ParseOptions, names, cancellationToken);
            var imports = globalImports.Concat(sourceIdentifiers.Imports).ToList();
            foreach (var (declaration, identifiers) in sourceIdentifiers.Declarations)
            {
                var type = CodeBaseModel.NoNode;
                IReadOnlyList<int>? nodes = null;
                foreach (var constant in constants)
                {
                    var typeNamesOfConstant = typeNames[constant];
                    var isUsed = false;
                    foreach (var identifier in identifiers)
                    {
                        if (identifier.Name != constant.Name)
                        {
                            continue;
                        }

                        if (identifier.Qualifier != null)
                        {
                            isUsed |= typeNamesOfConstant.Contains(identifier.Qualifier) || imports.Any(x => x.Alias == identifier.Qualifier && typeNamesOfConstant.Contains(x.Name));
                            continue;
                        }

                        type = type == CodeBaseModel.NoNode ? this.FindType(declaration, source) : type;
                        isUsed |= imports.Any(x => x.IsStatic && typeNamesOfConstant.Contains(x.Name)) || this.IsWithin(type, constant.Type, cancellationToken);
                    }

                    if (!isUsed)
                    {
                        continue;
                    }

                    nodes ??= this.namedDeclarationFinder.Find(declaration, project).Nodes;
                    foreach (var node in nodes)
                    {
                        foreach (var constantNode in constant.Nodes)
                        {
                            this.model.AddDependency(node, constantNode, DependencyKind.Reference);
                        }
                    }
                }

                if (nodes != null && declaration.IsConstant && ChangedConstant.TryCreate(declaration, project, this.namedDeclarationFinder, nodes) is { } constantThatUsesThem)
                {
                    constantsThatUseThem.Add(constantThatUsesThem);
                }
            }
        }
    }

    private int FindType(SourceDeclaration declaration, ProjectSource source)
    {
        return this.namedDeclarationFinder.FindDeclaredType(source.AssemblyName, declaration.Kind == DeclarationKind.Type ? declaration.MetadataName : declaration.ContainerMetadataName, out _);
    }

    private bool IsWithin(int type, int constantType, CancellationToken cancellationToken)
    {
        // A constant can be written by its name alone in its type, in the types that derive from it and in the types inside of those.
        for (var current = type; current != CodeBaseModel.NoNode; current = this.model.GetContainingType(current))
        {
            for (var baseType = current; baseType != CodeBaseModel.NoNode; baseType = this.model.GetBaseType(baseType))
            {
                if (baseType == constantType)
                {
                    return true;
                }

                // What a type derives from is known from the project that declares it.
                this.model.EnsureDeclarationsAreIndexed(this.model.GetId(baseType).Assembly, cancellationToken);
            }
        }

        return false;
    }

    private string? GetText(string filePath)
    {
        if (!this.texts.TryGetValue(filePath, out var text))
        {
            text = this.sourceTexts.GetText(filePath);
            this.texts.Add(filePath, text);
        }

        return text;
    }
}
