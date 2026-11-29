// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CodeBaseModel.cs" company="Sundews">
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
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// What an analysis knows about the code base: the indexes of its projects, merged into nodes and the dependencies between them.
/// A node is a member, a type or an assembly, and it is the same node in every project that refers to it.
/// The index of a project is merged at the time it is first needed, because getting it may mean indexing the project.
/// </summary>
internal sealed class CodeBaseModel
{
    /// <summary>
    /// The node that stands for no symbol.
    /// </summary>
    public const int NoNode = -1;

    private const string AssemblyIdPrefix = "A:";
    private const string TypeIdPrefix = "T:";
    private const char NestedTypeSeparator = '+';
    private const char IdSeparator = '.';
    private const char ArityPrefix = '`';

    private static readonly IReadOnlyList<Dependency> NoDependencies = Array.Empty<Dependency>();
    private static readonly IReadOnlyList<int> NoNodes = Array.Empty<int>();

    private readonly Dictionary<ProjectSource, MergedProject> mergedProjects = new();
    private readonly Dictionary<SymbolId, int> nodesById = new();
    private readonly List<Node> nodes = new();
    private readonly Dictionary<string, List<int>> nodesByAssembly = new(StringComparer.Ordinal);
    private readonly Dictionary<int, List<Dependency>> dependents = new();
    private readonly Dictionary<int, int> redirects = new();
    private readonly Dictionary<(int Type, string Name), List<int>> membersByName = new();
    private readonly Dictionary<int, List<int>> membersByType = new();
    private readonly Dictionary<(string Assembly, string MetadataName), int> typesByMetadataName = new();
    private readonly HashSet<string> assembliesWithDependents = new(StringComparer.Ordinal);

    public CodeBaseModel(IReadOnlyList<ProjectSource> sources)
    {
        this.Sources = sources;
        var assemblyNames = new HashSet<string>(sources.Select(x => x.AssemblyName), StringComparer.Ordinal);
        foreach (var source in sources)
        {
            // A project that is impacted as a whole impacts the projects that reference it, which is known without their indexes.
            var assemblyNode = this.GetAssemblyNode(source.AssemblyName);
            foreach (var referencedAssembly in source.ReferencedAssemblies)
            {
                if (assemblyNames.Contains(referencedAssembly))
                {
                    this.Add(new Dependency(assemblyNode, this.GetAssemblyNode(referencedAssembly), DependencyKind.Reference));
                }
            }
        }
    }

    /// <summary>
    /// Gets the projects of the code base.
    /// </summary>
    public IReadOnlyList<ProjectSource> Sources { get; }

    /// <summary>
    /// Gets the node of the symbol with the specified id.
    /// </summary>
    /// <param name="symbolId">The id of the symbol.</param>
    /// <returns>The node.</returns>
    public int GetNode(SymbolId symbolId)
    {
        if (!this.nodesById.TryGetValue(symbolId, out var node))
        {
            node = this.nodes.Count;
            this.nodes.Add(new Node(symbolId));
            this.nodesById.Add(symbolId, node);
            if (!this.nodesByAssembly.TryGetValue(symbolId.Assembly, out var nodesOfAssembly))
            {
                nodesOfAssembly = new List<int>();
                this.nodesByAssembly.Add(symbolId.Assembly, nodesOfAssembly);
            }

            nodesOfAssembly.Add(node);
        }

        return node;
    }

    /// <summary>
    /// Gets the node of the assembly with the specified name.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <returns>The node.</returns>
    public int GetAssemblyNode(string assemblyName)
    {
        var assemblyNode = this.GetNode(SymbolId.ForAssembly(assemblyName));
        var node = this.nodes[assemblyNode];
        node.Name ??= assemblyName;
        node.IsDeclared = true;
        return assemblyNode;
    }

    /// <summary>
    /// Gets the id of the specified node.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The id of the symbol of the node.</returns>
    public SymbolId GetId(int node)
    {
        return this.nodes[node].Id;
    }

    /// <summary>
    /// Gets a value indicating whether the specified node is an assembly.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c>, if the symbol of the node is an assembly, otherwise <c>false</c>.</returns>
    public bool IsAssembly(int node)
    {
        return this.nodes[node].Id.Id.StartsWith(AssemblyIdPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Gets a value indicating whether the specified node is a type.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c>, if the symbol of the node is a type, otherwise <c>false</c>.</returns>
    public bool IsType(int node)
    {
        return this.nodes[node].Id.Id.StartsWith(TypeIdPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Gets the description of the symbol of the specified node.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The code symbol.</returns>
    public CodeSymbol GetCodeSymbol(int node)
    {
        var nodeOfSymbol = this.nodes[node];
        return new CodeSymbol(nodeOfSymbol.Id, string.IsNullOrEmpty(nodeOfSymbol.Name) ? nodeOfSymbol.Id.Id : nodeOfSymbol.Name, nodeOfSymbol.Kind ?? GetKind(nodeOfSymbol.Id));
    }

    /// <summary>
    /// Gets the project of the specified source with its index merged into the model.
    /// </summary>
    /// <param name="source">The source of the project.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The merged project.</returns>
    public MergedProject GetMergedProject(ProjectSource source, CancellationToken cancellationToken)
    {
        if (this.mergedProjects.TryGetValue(source, out var mergedProject))
        {
            return mergedProject;
        }

        var index = source.GetIndex(cancellationToken);
        var nodesOfIndex = new int[index.Symbols.Length];
        for (var position = 0; position < nodesOfIndex.Length; position++)
        {
            nodesOfIndex[position] = this.GetNode(index.Symbols[position].Id);
        }

        mergedProject = new MergedProject(source, this.GetAssemblyNode(index.AssemblyName), nodesOfIndex, GetFiles(index));
        this.mergedProjects.Add(source, mergedProject);
        var declaredNodes = new List<int>();
        for (var position = 0; position < nodesOfIndex.Length; position++)
        {
            var symbol = index.Symbols[position];
            var node = this.nodes[nodesOfIndex[position]];
            if (node.ContainingType == NoNode)
            {
                node.ContainingType = mergedProject.GetNode(symbol.ContainingType);
            }

            // What a symbol is like comes from the project that declares it. Another project knows it only as far as it uses it.
            if (symbol.Id.Assembly != index.AssemblyName)
            {
                node.Kind ??= symbol.Kind;
                continue;
            }

            node.Kind = symbol.Kind;
            node.IsOverridable |= symbol.IsOverridable;
            if (string.IsNullOrEmpty(node.Name))
            {
                node.Name = symbol.Name;
            }

            if (node.MemberName.Length == 0)
            {
                node.MemberName = symbol.MemberName;
            }

            if (node.BaseType == NoNode)
            {
                node.BaseType = mergedProject.GetNode(symbol.BaseType);
            }

            if (symbol.Interfaces.Length > 0)
            {
                // A project that is built for several target frameworks may implement an interface for some of them only.
                node.Interfaces = node.Interfaces.Union(symbol.Interfaces.Select(mergedProject.GetNode)).ToArray();
            }

            if (symbol.IsDeclared && !node.IsDeclared)
            {
                node.IsDeclared = true;
                declaredNodes.Add(nodesOfIndex[position]);
            }
        }

        foreach (var declaredNode in declaredNodes)
        {
            this.AddDeclared(declaredNode);
        }

        foreach (var dependency in index.Dependencies)
        {
            this.Add(new Dependency(nodesOfIndex[dependency.Dependent], nodesOfIndex[dependency.DependsOn], dependency.Kind));
        }

        return mergedProject;
    }

    /// <summary>
    /// Makes sure that the model contains every dependency on a symbol that the specified assembly declares.
    /// Only the projects of the assembly and the projects that reference it can depend on such a symbol.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void EnsureDependentsAreIndexed(string assemblyName, CancellationToken cancellationToken)
    {
        if (!this.assembliesWithDependents.Add(assemblyName))
        {
            return;
        }

        foreach (var source in this.Sources)
        {
            if (source.AssemblyName == assemblyName || source.References(assemblyName))
            {
                this.GetMergedProject(source, cancellationToken);
            }
        }

        this.RedirectUndeclared(assemblyName);
    }

    /// <summary>
    /// Makes sure that the model contains what the projects of the specified assembly declare.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public void EnsureDeclarationsAreIndexed(string assemblyName, CancellationToken cancellationToken)
    {
        foreach (var source in this.Sources)
        {
            if (source.AssemblyName == assemblyName)
            {
                this.GetMergedProject(source, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Gets the dependencies that the dependents of the specified node have on it.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The dependencies on the node.</returns>
    public IReadOnlyList<Dependency> GetDependents(int node)
    {
        return this.dependents.TryGetValue(node, out var dependentsOfNode) ? dependentsOfNode : NoDependencies;
    }

    /// <summary>
    /// Gets the node that stands for the specified node: the node itself, or the type it is redirected to.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The node that takes part in the dependencies.</returns>
    public int Resolve(int node)
    {
        return this.redirects.TryGetValue(node, out var target) ? target : node;
    }

    /// <summary>
    /// Gets a value indicating whether the specified node is redirected to the type that declares it.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="target">The node of the type.</param>
    /// <returns><c>true</c>, if the node is redirected, otherwise <c>false</c>.</returns>
    public bool TryGetRedirect(int node, out int target)
    {
        return this.redirects.TryGetValue(node, out target);
    }

    /// <summary>
    /// Gets the type that the sources of the specified assembly declare with the specified metadata name.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="metadataName">The metadata name of the type, such as <c>Shop.Order+Line</c>.</param>
    /// <returns>The node of the type, or <see cref="NoNode"/>.</returns>
    public int GetDeclaredType(string assemblyName, string metadataName)
    {
        return this.typesByMetadataName.TryGetValue((assemblyName, metadataName), out var type) ? type : NoNode;
    }

    /// <summary>
    /// Gets the members of the specified name that the sources declare for the specified type.
    /// </summary>
    /// <param name="type">The node of the type.</param>
    /// <param name="name">The name of the members.</param>
    /// <returns>The nodes of the members.</returns>
    public IReadOnlyList<int> GetDeclaredMembers(int type, string name)
    {
        return this.membersByName.TryGetValue((type, name), out var members) ? members : NoNodes;
    }

    /// <summary>
    /// Gets the members that the sources declare for the specified type.
    /// </summary>
    /// <param name="type">The node of the type.</param>
    /// <returns>The nodes of the members.</returns>
    public IReadOnlyList<int> GetDeclaredMembers(int type)
    {
        return this.membersByType.TryGetValue(type, out var members) ? members : NoNodes;
    }

    /// <summary>
    /// Gets the name that the specified member is found by in its type.
    /// </summary>
    /// <param name="node">The node of a member.</param>
    /// <returns>The name, which is empty for what is not a member.</returns>
    public string GetMemberName(int node)
    {
        return this.nodes[node].MemberName;
    }

    /// <summary>
    /// Gets the types that the sources of the projects declare, of the projects whose indexes are part of the model.
    /// </summary>
    /// <returns>The nodes of the types.</returns>
    public IReadOnlyCollection<int> GetDeclaredTypes()
    {
        return this.typesByMetadataName.Values;
    }

    /// <summary>
    /// Gets the name of the specified type as it is written: without its namespace, the types that contain it and its type parameters.
    /// </summary>
    /// <param name="type">The node of the type.</param>
    /// <returns>The name.</returns>
    public string GetWrittenName(int type)
    {
        // The id of a type is its metadata name, with dots between the types that contain it as well.
        var id = this.nodes[type].Id.Id;
        var start = Math.Max(id.LastIndexOf(IdSeparator) + 1, TypeIdPrefix.Length);
        var arityIndex = id.IndexOf(ArityPrefix, start);
        return arityIndex < 0 ? id.Substring(start) : id.Substring(start, arityIndex - start);
    }

    /// <summary>
    /// Gets the type that contains the specified type or member.
    /// </summary>
    /// <param name="node">The node of a type or a member.</param>
    /// <returns>The node of the containing type, or <see cref="NoNode"/>.</returns>
    public int GetContainingType(int node)
    {
        return this.nodes[node].ContainingType;
    }

    /// <summary>
    /// Adds a dependency that no index has, such as the use of a constant, which the sources tell and an assembly does not.
    /// </summary>
    /// <param name="dependent">The node that depends.</param>
    /// <param name="dependsOn">The node it depends on.</param>
    /// <param name="kind">The kind of the dependency.</param>
    public void AddDependency(int dependent, int dependsOn, DependencyKind kind)
    {
        this.Add(new Dependency(dependent, dependsOn, kind));
    }

    /// <summary>
    /// Gets the base type of the specified type.
    /// </summary>
    /// <param name="type">The node of the type.</param>
    /// <returns>The node of the base type, or <see cref="NoNode"/> when the code base does not declare it.</returns>
    public int GetBaseType(int type)
    {
        return this.nodes[type].BaseType;
    }

    /// <summary>
    /// Gets all the interfaces of the specified type that the code base declares.
    /// </summary>
    /// <param name="type">The node of the type.</param>
    /// <returns>The nodes of the interfaces.</returns>
    public IReadOnlyList<int> GetInterfaces(int type)
    {
        return this.nodes[type].Interfaces;
    }

    /// <summary>
    /// Gets a value indicating whether the specified node is a member that is virtual, abstract or an override.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c>, if the member can be overridden or overrides, otherwise <c>false</c>.</returns>
    public bool IsOverridable(int node)
    {
        return this.nodes[node].IsOverridable;
    }

    private static Dictionary<string, MergedFile> GetFiles(ProjectIndex index)
    {
        var files = new Dictionary<string, MergedFile>(index.Files.Length, Paths.Comparer);
        foreach (var file in index.Files)
        {
            if (Path.IsPathRooted(file.Path))
            {
                files.TryAdd(Path.GetFullPath(file.Path), new MergedFile(file));
            }
        }

        return files;
    }

    private static CodeSymbolKind GetKind(SymbolId symbolId)
    {
        // The first character of a documentation comment id says what kind of symbol it identifies.
        return symbolId.Id.Length == 0
            ? CodeSymbolKind.Method
            : symbolId.Id[0] switch
            {
                'A' => CodeSymbolKind.Assembly,
                'T' => CodeSymbolKind.Type,
                'P' => CodeSymbolKind.Property,
                'F' => CodeSymbolKind.Field,
                'E' => CodeSymbolKind.Event,
                _ => CodeSymbolKind.Method,
            };
    }

    private void Add(Dependency dependency)
    {
        var dependent = this.Resolve(dependency.Dependent);
        var dependsOn = this.Resolve(dependency.DependsOn);
        if (dependent == dependsOn)
        {
            return;
        }

        if (!this.dependents.TryGetValue(dependsOn, out var dependentsOfNode))
        {
            dependentsOfNode = new List<Dependency>();
            this.dependents.Add(dependsOn, dependentsOfNode);
        }

        dependentsOfNode.Add(new Dependency(dependent, dependsOn, dependency.Kind));
    }

    private void AddDeclared(int declaredNode)
    {
        // The declared types and members are what a removed declaration is related to: the type that is left of it and the members of its name.
        var node = this.nodes[declaredNode];
        if (this.IsType(declaredNode))
        {
            this.typesByMetadataName.TryAdd((node.Id.Assembly, this.GetMetadataName(declaredNode)), declaredNode);
            return;
        }

        if (node.ContainingType == NoNode || node.MemberName.Length == 0)
        {
            return;
        }

        if (!this.membersByName.TryGetValue((node.ContainingType, node.MemberName), out var members))
        {
            members = new List<int>();
            this.membersByName.Add((node.ContainingType, node.MemberName), members);
        }

        members.Add(declaredNode);
        if (!this.membersByType.TryGetValue(node.ContainingType, out var membersOfType))
        {
            membersOfType = new List<int>();
            this.membersByType.Add(node.ContainingType, membersOfType);
        }

        membersOfType.Add(declaredNode);
    }

    private string GetMetadataName(int type)
    {
        // The id of a type is its metadata name, except that it does not tell the types that contain it from its namespace.
        var node = this.nodes[type];
        var id = node.Id.Id;
        return node.ContainingType == NoNode
            ? id.Substring(TypeIdPrefix.Length)
            : this.GetMetadataName(node.ContainingType) + NestedTypeSeparator + id.Substring(id.LastIndexOf(IdSeparator) + 1);
    }

    private void RedirectUndeclared(string assemblyName)
    {
        if (!this.nodesByAssembly.TryGetValue(assemblyName, out var nodesOfAssembly))
        {
            return;
        }

        // A project sees the symbols of another project through its assembly, where a member that the compiler declared looks like any other:
        // a default constructor, the members of a record. The project that declares the type has no declaration of it that could change, only that of the type.
        // The same goes for a member that is declared for another target framework than the one that was indexed. So what depends on such a member depends on its type.
        foreach (var undeclaredNode in nodesOfAssembly)
        {
            if (this.nodes[undeclaredNode].IsDeclared)
            {
                continue;
            }

            var target = this.GetDeclaredContainer(undeclaredNode);
            if (target == NoNode)
            {
                continue;
            }

            this.redirects[undeclaredNode] = target;
            if (this.dependents.Remove(undeclaredNode, out var dependentsOfNode))
            {
                foreach (var dependency in dependentsOfNode)
                {
                    this.Add(dependency);
                }
            }
        }
    }

    private int GetDeclaredContainer(int node)
    {
        for (var container = this.nodes[node].ContainingType; container != NoNode; container = this.nodes[container].ContainingType)
        {
            if (this.nodes[container].IsDeclared)
            {
                return container;
            }
        }

        return NoNode;
    }

    private sealed class Node(SymbolId id)
    {
        public SymbolId Id { get; } = id;

        public string? Name { get; set; }

        public CodeSymbolKind? Kind { get; set; }

        public string MemberName { get; set; } = string.Empty;

        public int ContainingType { get; set; } = NoNode;

        public int BaseType { get; set; } = NoNode;

        public IReadOnlyList<int> Interfaces { get; set; } = NoNodes;

        public bool IsDeclared { get; set; }

        public bool IsOverridable { get; set; }
    }
}
