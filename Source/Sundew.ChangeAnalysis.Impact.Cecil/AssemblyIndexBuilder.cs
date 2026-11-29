// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyIndexBuilder.cs" company="Sundews">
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
using Mono.Cecil.Cil;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Builds the index of a project from its assembly: the types and members the assembly declares, and what their code refers to.
/// It gives the same kind of index as indexing the compilation of the project does, as far as an assembly still tells:
/// what the compiler replaced by a value, such as a constant, is not in the code of an assembly, and neither is which declaration of a file declares what.
/// </summary>
internal sealed class AssemblyIndexBuilder
{
    private const int NoNode = ProjectIndex.None;
    private const string IndexerName = "this[]";
    private const string FinalizerName = "Finalize";
    private const string DelegateBaseTypeName = "System.MulticastDelegate";
    private const string StateMachineAttributeSuffix = "StateMachineAttribute";
    private const string ModuleInitializerAttributeName = "ModuleInitializerAttribute";
    private const string GetterPrefix = "get_";
    private const string SetterPrefix = "set_";
    private const string AdderPrefix = "add_";
    private const string RemoverPrefix = "remove_";
    private const string OperatorPrefix = "op_";
    private const string ConstructorName = ".ctor";
    private const string ExtensionAttributeName = "ExtensionAttribute";

    private readonly AssemblyDefinition assembly;
    private readonly ModuleDefinition module;
    private readonly string assemblyName;
    private readonly HashSet<string> codeBaseAssemblyNames;
    private readonly ImmutableArray<string> referencedAssemblyNames;
    private readonly Dictionary<SymbolId, int> nodesById = new();
    private readonly List<Symbol> symbols = new();
    private readonly List<IndexedDependency> dependencies = new();
    private readonly HashSet<IndexedDependency> dependencySet = new();

    public AssemblyIndexBuilder(AssemblyDefinition assembly, IEnumerable<string> codeBaseAssemblyNames, IEnumerable<string>? referencedAssemblyNames = null)
    {
        this.assembly = assembly;
        this.module = assembly.MainModule;
        this.assemblyName = assembly.Name.Name;
        this.codeBaseAssemblyNames = new HashSet<string>(codeBaseAssemblyNames, StringComparer.Ordinal) { this.assemblyName };

        // An assembly only refers to the assemblies it uses. A project also references the projects that a build says it does.
        this.referencedAssemblyNames = this.module.AssemblyReferences.Select(x => x.Name)
            .Concat(referencedAssemblyNames ?? [])
            .Where(x => x != this.assemblyName && this.codeBaseAssemblyNames.Contains(x))
            .Distinct()
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    /// <summary>
    /// Builds the index.
    /// </summary>
    /// <param name="entryPointProviders">The providers of the entry points.</param>
    /// <param name="debugInformation">What the debug information of the assembly tells about how it was compiled.</param>
    /// <param name="projectFilePath">The path of the project file, if it is known.</param>
    /// <returns>The index of the project of the assembly.</returns>
    public ProjectIndex Build(IEnumerable<IAssemblyEntryPointProvider> entryPointProviders, BuildOutput.DebugInformation debugInformation, string? projectFilePath)
    {
        var assemblyNode = this.GetOrAddNode(SymbolId.ForAssembly(this.assemblyName), CodeSymbolKind.Assembly);
        this.Declare(assemblyNode, this.assemblyName, string.Empty, false);
        this.AddAttributeReferences(assemblyNode, this.assembly);
        this.AddAttributeReferences(assemblyNode, this.module);
        foreach (var type in this.module.Types)
        {
            this.IndexType(type, assemblyNode);
        }

        var entryPoints = new List<IndexedEntryPoint>();
        var referencedProjects = this.GetReferencedProjects();
        foreach (var entryPointProvider in entryPointProviders)
        {
            foreach (var entryPoint in entryPointProvider.GetEntryPoints(this.assembly, referencedProjects))
            {
                var declarationNode = this.GetNode(entryPoint.Method);
                entryPoints.Add(new IndexedEntryPoint(
                    entryPointProvider.Kind,
                    new SymbolId(SymbolIds.GetAssemblyName(entryPoint.Method.DeclaringType), SymbolIds.GetMethodId(entryPoint.Method)),
                    entryPoint.Name,
                    entryPoint.Values,
                    declarationNode == NoNode ? null : new CodeSymbol(this.symbols[declarationNode].Id, DisplayNames.GetName(entryPoint.Method), this.symbols[declarationNode].Kind),
                    entryPoint.Dependencies.Select(this.GetNode).Where(x => x != NoNode).Distinct().Select(x => this.symbols[x].Id).ToImmutableArray()));
            }
        }

        // The symbols get the positions of their ids, so that the same assembly always gets the same index.
        var positions = new int[this.symbols.Count];
        var position = 0;
        foreach (var node in Enumerable.Range(0, this.symbols.Count).OrderBy(x => this.symbols[x].Id.Assembly, StringComparer.Ordinal).ThenBy(x => this.symbols[x].Id.Id, StringComparer.Ordinal))
        {
            positions[node] = position++;
        }

        int GetPosition(int node) => node == NoNode ? ProjectIndex.None : positions[node];

        var indexedSymbols = new IndexedSymbol[this.symbols.Count];
        for (var node = 0; node < this.symbols.Count; node++)
        {
            var symbol = this.symbols[node];
            indexedSymbols[positions[node]] = new IndexedSymbol(
                symbol.Id,
                symbol.Kind,
                symbol.Name,
                symbol.MemberName,
                GetPosition(symbol.ContainingType),
                GetPosition(symbol.BaseType),
                symbol.Interfaces.Select(GetPosition).OrderBy(x => x).ToImmutableArray(),
                symbol.IsDeclared,
                symbol.IsOverridable);
        }

        return new ProjectIndex(
            this.assemblyName,
            projectFilePath,
            debugInformation.LanguageVersion ?? string.Empty,
            debugInformation.PreprocessorSymbols,
            this.referencedAssemblyNames,
            indexedSymbols.ToImmutableArray(),
            debugInformation.Documents.Select(x => new IndexedFile(x, default)).ToImmutableArray(),
            this.dependencies.Select(x => new IndexedDependency(GetPosition(x.Dependent), GetPosition(x.DependsOn), x.Kind)).ToImmutableArray(),
            entryPoints
                .OrderBy(x => x.Kind, StringComparer.Ordinal)
                .ThenBy(x => x.Name, StringComparer.Ordinal)
                .ThenBy(x => x.Symbol.Id, StringComparer.Ordinal)
                .ToImmutableArray());
    }

    private static bool IsReadFailure(Exception exception)
    {
        // An assembly that a reference needs may not be there, and metadata that is newer than the reader may not be understood by it.
        return exception is AssemblyResolutionException or IOException or BadImageFormatException or NotSupportedException or InvalidOperationException or ArgumentException or NullReferenceException or IndexOutOfRangeException;
    }

    private static TypeDefinition? TryResolve(TypeReference? type)
    {
        if (type == null || type is GenericParameter)
        {
            return null;
        }

        try
        {
            return type as TypeDefinition ?? type.Resolve();
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    private static MethodDefinition? TryResolve(MethodReference method)
    {
        try
        {
            return method as MethodDefinition ?? method.Resolve();
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    private static FieldDefinition? TryResolve(FieldReference field)
    {
        try
        {
            return field as FieldDefinition ?? field.Resolve();
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return null;
        }
    }

    private static bool IsDelegate(TypeDefinition type)
    {
        return type.BaseType?.FullName == DelegateBaseTypeName;
    }

    private static bool IsFinalizer(MethodDefinition method)
    {
        return method.Name == FinalizerName && method.IsVirtual && !method.IsNewSlot && !method.HasParameters;
    }

    private static bool IsOverridable(MethodDefinition method)
    {
        // The implementation of an interface member is virtual in an assembly without being so in C#: it is final and has a slot of its own.
        return method.IsVirtual && !(method.IsFinal && method.IsNewSlot);
    }

    private static bool IsSameType(TypeReference type, TypeDefinition definition)
    {
        return type.GetElementType().FullName == definition.FullName;
    }

    private static IEnumerable<MethodDefinition> GetAccessors(PropertyDefinition property)
    {
        if (property.GetMethod != null)
        {
            yield return property.GetMethod;
        }

        if (property.SetMethod != null)
        {
            yield return property.SetMethod;
        }

        if (property.HasOtherMethods)
        {
            foreach (var otherMethod in property.OtherMethods)
            {
                yield return otherMethod;
            }
        }
    }

    private static IEnumerable<MethodDefinition> GetAccessors(EventDefinition @event)
    {
        if (@event.AddMethod != null)
        {
            yield return @event.AddMethod;
        }

        if (@event.RemoveMethod != null)
        {
            yield return @event.RemoveMethod;
        }

        if (@event.InvokeMethod != null)
        {
            yield return @event.InvokeMethod;
        }
    }

    private static List<TypeReference> GetAllInterfaces(TypeDefinition type)
    {
        // A type has the interfaces it lists, those they derive from and those of its base types.
        var interfaces = new List<TypeReference>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var types = new Queue<TypeDefinition>();
        for (var current = type; current != null; current = TryResolve(current.BaseType))
        {
            types.Enqueue(current);
        }

        while (types.Count > 0)
        {
            foreach (var interfaceImplementation in types.Dequeue().Interfaces)
            {
                if (!names.Add(interfaceImplementation.InterfaceType.GetElementType().FullName))
                {
                    continue;
                }

                interfaces.Add(interfaceImplementation.InterfaceType);
                var interfaceDefinition = TryResolve(interfaceImplementation.InterfaceType);
                if (interfaceDefinition != null)
                {
                    types.Enqueue(interfaceDefinition);
                }
            }
        }

        return interfaces;
    }

    private static List<MethodDefinition> FindImplementations(TypeDefinition type, TypeReference interfaceType, TypeDefinition interfaceDefinition, MethodDefinition interfaceMethod)
    {
        // An implementation either says which interface member it implements, or it is the public member of the same name and parameters.
        var implementations = new List<MethodDefinition>();
        for (var current = type; current != null; current = TryResolve(current.BaseType))
        {
            implementations.AddRange(current.Methods.Where(x => x.HasOverrides && x.Overrides.Any(overridden =>
                overridden.Name == interfaceMethod.Name && IsSameType(overridden.DeclaringType, interfaceDefinition) && Signatures.HasParametersOf(overridden, interfaceMethod, null, true))));
        }

        // An interface implements a member of another interface only by saying so.
        if (implementations.Count > 0 || type.IsInterface)
        {
            return implementations;
        }

        // A type lists its interfaces with what it constructs them from, so its own members are compared exactly.
        // What a base type constructs an interface from is not followed, so for its members a type parameter can be any type.
        var isListed = type.Interfaces.Any(x => x.InterfaceType == interfaceType);
        for (var current = type; current != null; current = TryResolve(current.BaseType))
        {
            var isExact = isListed && current == type;
            implementations.AddRange(current.Methods.Where(x =>
                x.Name == interfaceMethod.Name
                && x.IsPublic
                && x.IsStatic == interfaceMethod.IsStatic
                && x.GenericParameters.Count == interfaceMethod.GenericParameters.Count
                && Signatures.HasParametersOf(x, interfaceMethod, interfaceType as GenericInstanceType, isExact)));
            if (implementations.Count > 0)
            {
                return implementations;
            }
        }

        return implementations;
    }

    private static MethodDefinition? FindOverridden(MethodDefinition method)
    {
        // The type says what it constructs its base type from. What the base types above that are constructed from is not followed.
        var isDirectBaseType = true;
        for (var baseTypeReference = method.DeclaringType.BaseType; TryResolve(baseTypeReference) is { } baseType; baseTypeReference = baseType.BaseType)
        {
            var overridden = baseType.Methods.FirstOrDefault(x =>
                x.Name == method.Name
                && x.IsVirtual
                && x.GenericParameters.Count == method.GenericParameters.Count
                && Signatures.HasParametersOf(method, x, baseTypeReference as GenericInstanceType, isDirectBaseType));
            if (overridden != null)
            {
                return overridden;
            }

            isDirectBaseType = false;
        }

        return null;
    }

    private static FieldReference? GetAssignedField(IList<Instruction> instructions, int index, bool isStatic)
    {
        // A field is assigned by storing a value in it, and one of a value type also by initializing it where it is.
        var instruction = instructions[index];
        var code = instruction.OpCode.Code;
        if (code == (isStatic ? Code.Stsfld : Code.Stfld))
        {
            return instruction.Operand as FieldReference;
        }

        return code == Code.Initobj && index > 0 && instructions[index - 1].OpCode.Code == (isStatic ? Code.Ldsflda : Code.Ldflda)
            ? instructions[index - 1].Operand as FieldReference
            : null;
    }

    private static bool IsWithin(TypeDefinition? type, TypeReference containerType)
    {
        // What the compiler made for a member, such as the type of a lambda, is nested in the type of the member.
        var containerName = containerType.GetElementType().FullName;
        for (var current = type; current != null; current = current.DeclaringType)
        {
            if (current.FullName == containerName)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(ICustomAttributeProvider attributeProvider, string attributeName)
    {
        return attributeProvider.HasCustomAttributes && attributeProvider.CustomAttributes.Any(x => x.AttributeType.Name == attributeName);
    }

    private List<AssemblyDefinition> GetReferencedProjects()
    {
        var referencedProjects = new List<AssemblyDefinition>();
        foreach (var referencedAssemblyName in this.referencedAssemblyNames)
        {
            try
            {
                var assemblyReference = this.module.AssemblyReferences.FirstOrDefault(x => x.Name == referencedAssemblyName) ?? new AssemblyNameReference(referencedAssemblyName, new Version(0, 0, 0, 0));
                if (this.module.AssemblyResolver.Resolve(assemblyReference) is { } referencedProject)
                {
                    referencedProjects.Add(referencedProject);
                }
            }
            catch (Exception exception) when (IsReadFailure(exception))
            {
                // The assembly of a project that is not there has no entry points and nothing that runs for one.
            }
        }

        return referencedProjects;
    }

    private void IndexType(TypeDefinition type, int assemblyNode)
    {
        if (GeneratedCode.IsGeneratedType(type))
        {
            return;
        }

        var typeNode = this.GetTypeNode(type);
        if (typeNode == NoNode)
        {
            return;
        }

        this.Declare(typeNode, DisplayNames.GetName(type), string.Empty, false);
        var symbol = this.symbols[typeNode];
        symbol.BaseType = this.GetTypeNode(type.BaseType);
        symbol.Interfaces = GetAllInterfaces(type).Select(this.GetTypeNode).Where(x => x != NoNode).Distinct().ToList();

        // What the type declares outside of its members: attributes, base types and constraints.
        this.AddAttributeReferences(typeNode, type);
        this.AddTypeReferences(typeNode, type.BaseType);
        foreach (var interfaceImplementation in type.Interfaces)
        {
            this.AddTypeReferences(typeNode, interfaceImplementation.InterfaceType);
        }

        this.AddGenericParameterReferences(typeNode, type);
        var isDelegate = IsDelegate(type);
        foreach (var field in type.Fields)
        {
            this.Index(field);
        }

        foreach (var property in type.Properties)
        {
            this.Index(property, typeNode);
        }

        foreach (var @event in type.Events)
        {
            this.Index(@event);
        }

        foreach (var method in type.Methods)
        {
            // The methods of a delegate are the delegate, and an accessor is its property or event.
            if (!isDelegate && method.SemanticsAttributes == MethodSemanticsAttributes.None)
            {
                this.Index(method, typeNode, assemblyNode);
            }
        }

        this.AddEnumMemberDependencies(type, typeNode);
        this.AddTypeRelations(type, typeNode);

        foreach (var nestedType in type.NestedTypes)
        {
            this.IndexType(nestedType, assemblyNode);
        }
    }

    private int Index(FieldDefinition field)
    {
        if (field.IsSpecialName && field.IsRuntimeSpecialName)
        {
            return NoNode;
        }

        // The field that the compiler declares for a property or an event is that property or event.
        var node = this.GetNode(field);
        if (node == NoNode || this.symbols[node].Kind != CodeSymbolKind.Field)
        {
            return NoNode;
        }

        this.Declare(node, DisplayNames.GetName(field), field.Name, false);
        this.AddTypeReferences(node, field.FieldType);
        this.AddAttributeReferences(node, field);
        return node;
    }

    private int Index(PropertyDefinition property, int typeNode)
    {
        var node = this.GetNode(property);
        var accessors = GetAccessors(property).ToList();
        this.Declare(node, DisplayNames.GetName(property), property.HasParameters ? IndexerName : property.Name, accessors.Any(IsOverridable));
        this.AddTypeReferences(node, property.PropertyType);
        this.AddAttributeReferences(node, property);
        foreach (var accessor in accessors)
        {
            this.AddMethodReferences(node, accessor, null);
        }

        if (accessors.Any(GeneratedCode.HasCompilerGeneratedAttribute) && GeneratedCode.IsRecord(property.DeclaringType))
        {
            // A property of a record whose accessors the compiler wrote may be one that the declaration of the record declares, as it does for its parameters.
            // An assembly does not tell those from the ones that are declared on their own, so each of them changes with its type.
            this.Add(node, typeNode, DependencyKind.Reference);
        }

        return node;
    }

    private int Index(EventDefinition @event)
    {
        var node = this.GetNode(@event);
        var accessors = GetAccessors(@event).ToList();
        this.Declare(node, DisplayNames.GetName(@event), @event.Name, accessors.Any(IsOverridable));
        this.AddTypeReferences(node, @event.EventType);
        this.AddAttributeReferences(node, @event);
        foreach (var accessor in accessors)
        {
            this.AddMethodReferences(node, accessor, null);
        }

        return node;
    }

    private int Index(MethodDefinition method, int typeNode, int assemblyNode)
    {
        if (GeneratedCode.IsPartOfAnotherMember(method))
        {
            // The member that the code belongs to is the one that refers to it.
            return NoNode;
        }

        if (GeneratedCode.IsDeclaredByCompiler(method))
        {
            // What the compiler declares for a type, such as the members of a record, has no declaration of its own: it is the type.
            // It reads the members of its type, as a record does to compare and to print them. No source says so,
            // and it would make each member of the type something that everything that uses the type depends on.
            var dependencyCount = this.dependencies.Count;
            this.AddMethodReferences(typeNode, method, null);
            this.RemoveDependenciesOnMembers(typeNode, dependencyCount);
            return NoNode;
        }

        if (method.IsConstructor && method.IsStatic && method.DeclaringType.IsBeforeFieldInit)
        {
            // The sources declare no static constructor: this one is what the compiler made of the initializers of the static fields.
            this.AddStaticInitializerReferences(typeNode, method);
            return NoNode;
        }

        var node = this.GetNode(method);
        if (node == NoNode)
        {
            return NoNode;
        }

        this.Declare(node, DisplayNames.GetName(method), method.Name, IsOverridable(method));

        // A constructor of a value type has no call that tells its own code from the initializers of the fields, so what it assigns has its value from it.
        var owners = method.IsConstructor && !method.IsStatic ? this.GetInitializerOwners(node, typeNode, method) : null;
        var assignedMembers = method.IsConstructor && owners == null ? new List<int>() : null;
        this.AddMethodReferences(node, method, assignedMembers, owners);
        if (method.IsConstructor || IsFinalizer(method))
        {
            // Nothing in the code base has to call a constructor or a finalizer for it to run: it runs for whatever uses the type.
            this.Add(typeNode, node, DependencyKind.Member);
        }

        if (assignedMembers != null)
        {
            // An initializer is code of the constructor in an assembly, so what a constructor assigns has its value from it.
            foreach (var assignedMember in assignedMembers)
            {
                this.Add(assignedMember, node, DependencyKind.Reference);
            }
        }

        if (method.IsStatic && method.HasCustomAttributes && method.CustomAttributes.Any(x => x.AttributeType.Name == ModuleInitializerAttributeName))
        {
            // A module initializer runs when the assembly is loaded.
            this.Add(assemblyNode, node, DependencyKind.Member);
        }

        return node;
    }

    private void AddEnumMemberDependencies(TypeDefinition type, int typeNode)
    {
        // The compiler replaces a constant by its value wherever it is used, so an assembly does not say what uses it. An analysis finds that in the sources,
        // by the name of the member. An enum is also used without naming a member: by a number that is converted to it, by the names of its values, by all of its values.
        // So the members of an enum are part of it: what uses the enum is taken to use each of them.
        if (!type.IsEnum)
        {
            return;
        }

        foreach (var field in type.Fields)
        {
            if (field.IsLiteral)
            {
                this.Add(typeNode, this.GetNode(field), DependencyKind.Member);
            }
        }
    }

    private void AddTypeRelations(TypeDefinition type, int typeNode)
    {
        foreach (var interfaceType in GetAllInterfaces(type))
        {
            var interfaceDefinition = TryResolve(interfaceType);
            if (interfaceDefinition == null)
            {
                continue;
            }

            var isDeclaredByCodeBase = this.codeBaseAssemblyNames.Contains(SymbolIds.GetAssemblyName(interfaceDefinition));
            foreach (var interfaceMethod in interfaceDefinition.Methods)
            {
                if (!interfaceMethod.IsVirtual)
                {
                    continue;
                }

                foreach (var implementation in FindImplementations(type, interfaceType, interfaceDefinition, interfaceMethod))
                {
                    this.AddImplementation(typeNode, isDeclaredByCodeBase ? this.GetNode(interfaceMethod) : NoNode, this.GetNode(implementation));
                }
            }
        }

        foreach (var method in type.Methods)
        {
            // An override uses the slot of the member it overrides.
            if (!method.IsVirtual || method.IsNewSlot || method.IsStatic)
            {
                continue;
            }

            var overridden = FindOverridden(method);
            var isDeclaredByCodeBase = overridden != null && this.codeBaseAssemblyNames.Contains(SymbolIds.GetAssemblyName(overridden.DeclaringType));
            this.AddImplementation(typeNode, isDeclaredByCodeBase ? this.GetNode(overridden!) : NoNode, this.GetNode(method));
        }
    }

    private void AddImplementation(int typeNode, int abstractionNode, int implementationNode)
    {
        if (abstractionNode != NoNode)
        {
            // Code that uses the abstraction may run the implementation, so what impacts the implementation impacts the abstraction.
            this.Add(abstractionNode, implementationNode, DependencyKind.Implementation);
            return;
        }

        // The abstraction is declared outside of the code base, so the code that uses it cannot be seen. Whatever uses the type may cause that.
        this.Add(typeNode, implementationNode, DependencyKind.Member);
    }

    private int[]? GetInitializerOwners(int constructorNode, int typeNode, MethodDefinition constructor)
    {
        // The initializers of the instance fields of a class are the first code of each constructor that calls a constructor of the base type.
        // The code up to where a field of the type is assigned is the initializer of that field, so it refers to what the sources of the field refer to.
        // A constructor that calls another one of its type has none of them.
        var type = constructor.DeclaringType;
        if (type.IsValueType || type.BaseType == null || !constructor.HasBody)
        {
            return null;
        }

        var instructions = constructor.Body.Instructions;
        var baseTypeName = type.BaseType.GetElementType().FullName;
        var callIndex = -1;
        var callsBaseType = false;
        for (var index = 0; index < instructions.Count && callIndex < 0; index++)
        {
            if (instructions[index].OpCode.Code == Code.Call && instructions[index].Operand is MethodReference { Name: ConstructorName } calledConstructor)
            {
                callsBaseType = calledConstructor.DeclaringType.GetElementType().FullName == baseTypeName;
                callIndex = callsBaseType || IsSameType(calledConstructor.DeclaringType, type) ? index : -1;
            }
        }

        if (callIndex < 0)
        {
            return null;
        }

        var owners = new int[instructions.Count];
        var owner = constructorNode;
        for (var index = instructions.Count - 1; index >= 0; index--)
        {
            if (callsBaseType
                && index < callIndex
                && GetAssignedField(instructions, index, false) is { } fieldReference
                && IsSameType(fieldReference.DeclaringType, type))
            {
                var fieldNode = this.GetFieldNode(fieldReference);
                if (fieldNode != NoNode)
                {
                    // The initializer of an instance field runs when an instance is created, like a constructor.
                    owner = fieldNode;
                    this.Add(typeNode, fieldNode, DependencyKind.Member);
                }
            }

            owners[index] = owner;
        }

        return owners;
    }

    private void RemoveDependenciesOnMembers(int typeNode, int start)
    {
        for (var index = this.dependencies.Count - 1; index >= start; index--)
        {
            // A type that is nested in the type is not one of its members: code that a source generator marks as made by the compiler may refer to it.
            var dependency = this.dependencies[index];
            var dependsOn = this.symbols[dependency.DependsOn];
            if (dependency.Dependent == typeNode && dependsOn.ContainingType == typeNode && dependsOn.Kind != CodeSymbolKind.Type)
            {
                this.dependencies.RemoveAt(index);
                this.dependencySet.Remove(dependency);
            }
        }
    }

    private void AddMethodReferences(int dependent, MethodDefinition method, List<int>? assignedMembers, int[]? owners = null)
    {
        this.AddTypeReferences(dependent, method.ReturnType);
        this.AddAttributeReferences(dependent, method.MethodReturnType);
        foreach (var parameter in method.Parameters)
        {
            this.AddTypeReferences(dependent, parameter.ParameterType);
            this.AddAttributeReferences(dependent, parameter);
        }

        this.AddAttributeReferences(dependent, method);
        this.AddGenericParameterReferences(dependent, method);
        this.AddBodyReferences(dependent, method, new HashSet<MethodDefinition> { method }, assignedMembers, owners);
    }

    private void AddGenericParameterReferences(int dependent, IGenericParameterProvider genericParameterProvider)
    {
        if (!genericParameterProvider.HasGenericParameters)
        {
            return;
        }

        foreach (var genericParameter in genericParameterProvider.GenericParameters)
        {
            this.AddAttributeReferences(dependent, genericParameter);
            foreach (var constraint in genericParameter.Constraints)
            {
                this.AddTypeReferences(dependent, constraint.ConstraintType);
            }
        }
    }

    private void AddBodyReferences(int dependent, MethodDefinition method, HashSet<MethodDefinition> visitedMethods, List<int>? assignedMembers, int[]? owners = null)
    {
        try
        {
            // An iterator or an asynchronous method only creates its state machine: its code is in the methods of that type.
            foreach (var attribute in method.CustomAttributes)
            {
                if (attribute.AttributeType.Name.EndsWith(StateMachineAttributeSuffix, StringComparison.Ordinal)
                    && attribute.ConstructorArguments is [{ Value: TypeReference stateMachineType }]
                    && TryResolve(stateMachineType) is { } stateMachine)
                {
                    foreach (var stateMachineMethod in stateMachine.Methods)
                    {
                        if (visitedMethods.Add(stateMachineMethod))
                        {
                            this.AddBodyReferences(dependent, stateMachineMethod, visitedMethods, null);
                        }
                    }
                }
            }

            if (!method.HasBody)
            {
                return;
            }

            var body = method.Body;
            foreach (var variable in body.Variables)
            {
                this.AddTypeReferences(dependent, variable.VariableType);
            }

            foreach (var exceptionHandler in body.ExceptionHandlers)
            {
                this.AddTypeReferences(dependent, exceptionHandler.CatchType);
            }

            for (var index = 0; index < body.Instructions.Count; index++)
            {
                // The code of an initializer belongs to the field it initializes and not to the constructor it is in.
                this.AddInstructionReferences(owners == null ? dependent : owners[index], method, body.Instructions[index], visitedMethods, assignedMembers);
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            // What could not be read of a method is not known, and what was read still is.
        }
    }

    private void AddStaticInitializerReferences(int typeNode, MethodDefinition typeInitializer)
    {
        // A type that declares no static constructor has a type initializer that is the initializers of its static fields, one after the other.
        // The code up to where a field of the type is assigned is the initializer of that field, so it refers to what the sources of the field refer to.
        try
        {
            if (!typeInitializer.HasBody)
            {
                return;
            }

            var instructions = typeInitializer.Body.Instructions;
            var owners = new int[instructions.Count];
            var owner = typeNode;
            for (var index = instructions.Count - 1; index >= 0; index--)
            {
                if (GetAssignedField(instructions, index, true) is { } fieldReference && IsSameType(fieldReference.DeclaringType, typeInitializer.DeclaringType))
                {
                    var fieldNode = this.GetFieldNode(fieldReference);
                    owner = fieldNode == NoNode ? owner : fieldNode;
                }

                owners[index] = owner;
            }

            var visitedMethods = new HashSet<MethodDefinition> { typeInitializer };
            for (var index = 0; index < instructions.Count; index++)
            {
                this.AddInstructionReferences(owners[index], typeInitializer, instructions[index], visitedMethods, null);
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            // What could not be read of the initializers is not known, and what was read still is.
        }
    }

    private void AddInstructionReferences(int dependent, MethodDefinition method, Instruction instruction, HashSet<MethodDefinition> visitedMethods, List<int>? assignedMembers)
    {
        switch (instruction.Operand)
        {
            case MethodReference methodReference:
                this.AddMethodReference(dependent, methodReference, visitedMethods, method.DeclaringType);
                break;
            case FieldReference fieldReference:
                var code = instruction.OpCode.Code;
                var fieldNode = this.AddFieldReference(dependent, fieldReference, code is Code.Ldsfld or Code.Ldsflda or Code.Stsfld, method.DeclaringType);
                if (fieldNode != NoNode && assignedMembers != null && code is Code.Stfld or Code.Stsfld)
                {
                    assignedMembers.Add(fieldNode);
                }

                break;
            case TypeReference typeReference:
                this.AddTypeReferences(dependent, typeReference);
                break;
            case CallSite callSite:
                this.AddTypeReferences(dependent, callSite.ReturnType);
                foreach (var parameter in callSite.Parameters)
                {
                    this.AddTypeReferences(dependent, parameter.ParameterType);
                }

                break;
        }
    }

    private bool IsReachedByTypeName(MethodReference method, TypeDefinition? callerType)
    {
        // The sources name the type of a static member to reach it, except from inside of the type, for an operator and for an extension member.
        if (IsWithin(callerType, method.DeclaringType) || method.Name.StartsWith(OperatorPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        return this.GetTypeNode(method.DeclaringType) == NoNode
               || TryResolve(method) is not { } definition
               || !(HasAttribute(definition, ExtensionAttributeName) || GeneratedCode.IsExtensionBlockMember(definition));
    }

    private int GetNamedArgumentNode(TypeReference attributeType, string name, bool isProperty)
    {
        // An attribute sets the properties and fields that it names, which its type or one of the base types of that declares.
        if (this.GetTypeNode(attributeType) == NoNode)
        {
            return NoNode;
        }

        for (var current = TryResolve(attributeType); current != null; current = TryResolve(current.BaseType))
        {
            IMemberDefinition? member = isProperty ? current.Properties.FirstOrDefault(x => x.Name == name) : current.Fields.FirstOrDefault(x => x.Name == name);
            if (member != null)
            {
                return this.GetNode(member);
            }
        }

        return NoNode;
    }

    private void AddMethodReference(int dependent, MethodReference reference, HashSet<MethodDefinition>? visitedMethods, TypeDefinition? callerType = null)
    {
        if (reference is GenericInstanceMethod genericInstanceMethod)
        {
            foreach (var genericArgument in genericInstanceMethod.GenericArguments)
            {
                this.AddTypeReferences(dependent, genericArgument);
            }
        }

        var method = reference.GetElementMethod();
        if (method.DeclaringType is GenericInstanceType genericInstanceType)
        {
            foreach (var genericArgument in genericInstanceType.GenericArguments)
            {
                this.AddTypeReferences(dependent, genericArgument);
            }
        }

        if (visitedMethods != null && SymbolIds.GetAssemblyName(method.DeclaringType) == this.assemblyName && TryResolve(method) is { } definition && GeneratedCode.IsPartOfAnotherMember(definition))
        {
            // The code of a lambda or a local function is code of the member that declares it.
            if (visitedMethods.Add(definition))
            {
                this.AddTypeReferences(dependent, definition.ReturnType);
                foreach (var parameter in definition.Parameters)
                {
                    this.AddTypeReferences(dependent, parameter.ParameterType);
                }

                this.AddBodyReferences(dependent, definition, visitedMethods, null);
            }

            return;
        }

        this.Add(dependent, this.GetMethodNode(reference), DependencyKind.Reference);
        if (method.Name == ConstructorName || (!method.HasThis && this.IsReachedByTypeName(method, callerType)))
        {
            // Creating an object uses its type, and a static member is reached through the name of its type.
            this.Add(dependent, this.GetTypeNode(method.DeclaringType), DependencyKind.Reference);
        }
    }

    private int AddFieldReference(int dependent, FieldReference reference, bool isStatic, TypeDefinition? callerType)
    {
        if (reference.DeclaringType is GenericInstanceType genericInstanceType)
        {
            foreach (var genericArgument in genericInstanceType.GenericArguments)
            {
                this.AddTypeReferences(dependent, genericArgument);
            }
        }

        var node = this.GetFieldNode(reference);
        this.Add(dependent, node, DependencyKind.Reference);
        if (isStatic && !IsWithin(callerType, reference.DeclaringType))
        {
            this.Add(dependent, this.GetTypeNode(reference.DeclaringType), DependencyKind.Reference);
        }

        return node;
    }

    private void AddTypeReferences(int dependent, TypeReference? type)
    {
        switch (type)
        {
            case null:
            case GenericParameter:
                break;
            case GenericInstanceType genericInstanceType:
                this.AddTypeReferences(dependent, genericInstanceType.ElementType);
                foreach (var genericArgument in genericInstanceType.GenericArguments)
                {
                    this.AddTypeReferences(dependent, genericArgument);
                }

                break;
            case FunctionPointerType functionPointerType:
                this.AddTypeReferences(dependent, functionPointerType.ReturnType);
                foreach (var parameter in functionPointerType.Parameters)
                {
                    this.AddTypeReferences(dependent, parameter.ParameterType);
                }

                break;
            case TypeSpecification typeSpecification:
                this.AddTypeReferences(dependent, typeSpecification.ElementType);
                break;
            default:
                this.Add(dependent, this.GetTypeNode(type), DependencyKind.Reference);
                break;
        }
    }

    private void AddAttributeReferences(int dependent, ICustomAttributeProvider attributeProvider)
    {
        if (!attributeProvider.HasCustomAttributes)
        {
            return;
        }

        foreach (var attribute in attributeProvider.CustomAttributes)
        {
            try
            {
                this.AddMethodReference(dependent, attribute.Constructor, null);
                foreach (var argument in attribute.ConstructorArguments)
                {
                    this.AddAttributeArgumentReferences(dependent, argument);
                }

                foreach (var namedArgument in attribute.Properties)
                {
                    this.AddAttributeArgumentReferences(dependent, namedArgument.Argument);
                    this.Add(dependent, this.GetNamedArgumentNode(attribute.AttributeType, namedArgument.Name, true), DependencyKind.Reference);
                }

                foreach (var namedArgument in attribute.Fields)
                {
                    this.AddAttributeArgumentReferences(dependent, namedArgument.Argument);
                    this.Add(dependent, this.GetNamedArgumentNode(attribute.AttributeType, namedArgument.Name, false), DependencyKind.Reference);
                }
            }
            catch (Exception exception) when (IsReadFailure(exception))
            {
                // The arguments of an attribute cannot be read when the assembly of one of their types is not there.
            }
        }
    }

    private void AddAttributeArgumentReferences(int dependent, CustomAttributeArgument argument)
    {
        this.AddTypeReferences(dependent, argument.Type);
        switch (argument.Value)
        {
            case TypeReference typeReference:
                this.AddTypeReferences(dependent, typeReference);
                break;
            case CustomAttributeArgument boxedArgument:
                this.AddAttributeArgumentReferences(dependent, boxedArgument);
                break;
            case CustomAttributeArgument[] elements:
                foreach (var element in elements)
                {
                    this.AddAttributeArgumentReferences(dependent, element);
                }

                break;
        }
    }

    private void Add(int dependent, int dependsOn, DependencyKind kind)
    {
        if (dependent == NoNode || dependsOn == NoNode || dependent == dependsOn)
        {
            return;
        }

        var dependency = new IndexedDependency(dependent, dependsOn, kind);
        if (this.dependencySet.Add(dependency))
        {
            this.dependencies.Add(dependency);
        }
    }

    private void Declare(int node, string name, string memberName, bool isOverridable)
    {
        var symbol = this.symbols[node];
        symbol.Name = name;
        symbol.MemberName = memberName;
        symbol.IsDeclared = true;
        symbol.IsOverridable = isOverridable;
    }

    private int GetOrAddNode(SymbolId symbolId, CodeSymbolKind kind)
    {
        if (!this.nodesById.TryGetValue(symbolId, out var node))
        {
            node = this.symbols.Count;
            this.symbols.Add(new Symbol(symbolId, kind));
            this.nodesById.Add(symbolId, node);
        }

        return node;
    }

    private int GetMemberNode(string memberAssemblyName, string id, CodeSymbolKind kind, TypeReference declaringType)
    {
        var node = this.GetOrAddNode(new SymbolId(memberAssemblyName, id), kind);
        var symbol = this.symbols[node];
        if (symbol.ContainingType == NoNode)
        {
            symbol.ContainingType = this.GetTypeNode(declaringType);
        }

        return node;
    }

    private int GetTypeNode(TypeReference? type)
    {
        // An array, a reference or a constructed type is the type it is made of.
        while (type is TypeSpecification typeSpecification)
        {
            type = typeSpecification.ElementType;
        }

        if (type == null || type is GenericParameter)
        {
            return NoNode;
        }

        var typeAssemblyName = SymbolIds.GetAssemblyName(type);
        if (!this.codeBaseAssemblyNames.Contains(typeAssemblyName))
        {
            return NoNode;
        }

        if (typeAssemblyName == this.assemblyName && TryResolve(type) is { } definition && GeneratedCode.IsGeneratedType(definition))
        {
            return NoNode;
        }

        var node = this.GetOrAddNode(new SymbolId(typeAssemblyName, SymbolIds.GetTypeId(type)), CodeSymbolKind.Type);
        var symbol = this.symbols[node];
        if (symbol.ContainingType == NoNode && type.DeclaringType != null)
        {
            symbol.ContainingType = this.GetTypeNode(type.DeclaringType);
        }

        return node;
    }

    private int GetDeclaredTypeNode(TypeDefinition type)
    {
        // What the compiler made stands for the type that the sources declare around it.
        for (var current = type; current != null; current = current.DeclaringType)
        {
            if (!GeneratedCode.IsGeneratedType(current))
            {
                return this.GetTypeNode(current);
            }
        }

        return NoNode;
    }

    private int GetMethodNode(MethodReference reference)
    {
        var method = reference.GetElementMethod();
        var declaringType = method.DeclaringType;
        if (declaringType == null)
        {
            return NoNode;
        }

        var memberAssemblyName = SymbolIds.GetAssemblyName(declaringType);
        if (!this.codeBaseAssemblyNames.Contains(memberAssemblyName))
        {
            return NoNode;
        }

        if (TryResolve(method) is { } definition)
        {
            return this.GetNode(definition);
        }

        // The assembly that declares the method is not there, so the method is taken for what its name says it is.
        var name = method.Name;
        if (name.StartsWith(GetterPrefix, StringComparison.Ordinal))
        {
            return this.GetMemberNode(memberAssemblyName, SymbolIds.GetPropertyId(declaringType, name.Substring(GetterPrefix.Length), method.Parameters.Select(x => x.ParameterType)), CodeSymbolKind.Property, declaringType);
        }

        if (name.StartsWith(SetterPrefix, StringComparison.Ordinal))
        {
            var parameterTypes = method.Parameters.Take(method.Parameters.Count - 1).Select(x => x.ParameterType);
            return this.GetMemberNode(memberAssemblyName, SymbolIds.GetPropertyId(declaringType, name.Substring(SetterPrefix.Length), parameterTypes), CodeSymbolKind.Property, declaringType);
        }

        if (name.StartsWith(AdderPrefix, StringComparison.Ordinal) || name.StartsWith(RemoverPrefix, StringComparison.Ordinal))
        {
            return this.GetMemberNode(memberAssemblyName, SymbolIds.GetEventId(declaringType, name.Substring(name.IndexOf('_') + 1)), CodeSymbolKind.Event, declaringType);
        }

        return this.GetMemberNode(memberAssemblyName, SymbolIds.GetMethodId(method), CodeSymbolKind.Method, declaringType);
    }

    private int GetFieldNode(FieldReference reference)
    {
        var declaringType = reference.DeclaringType;
        var memberAssemblyName = SymbolIds.GetAssemblyName(declaringType);
        if (!this.codeBaseAssemblyNames.Contains(memberAssemblyName))
        {
            return NoNode;
        }

        if (TryResolve(reference) is { } definition)
        {
            return this.GetNode(definition);
        }

        if (GeneratedCode.GetAutomaticPropertyName(reference.Name) is { } propertyName)
        {
            return this.GetMemberNode(memberAssemblyName, SymbolIds.GetPropertyId(declaringType, propertyName, []), CodeSymbolKind.Property, declaringType);
        }

        return GeneratedCode.HasGeneratedName(reference.Name)
            ? NoNode
            : this.GetMemberNode(memberAssemblyName, SymbolIds.GetFieldId(declaringType, reference.Name), CodeSymbolKind.Field, declaringType);
    }

    private int GetNode(IMemberDefinition member)
    {
        return member switch
        {
            TypeDefinition type => this.GetDeclaredTypeNode(type),
            MethodDefinition method => this.GetNode(method),
            PropertyDefinition property => this.GetNode(property),
            EventDefinition @event => this.GetNode(@event),
            FieldDefinition field => this.GetNode(field),
            _ => NoNode,
        };
    }

    private int GetNode(MethodDefinition method)
    {
        var declaringType = method.DeclaringType;
        if (method.SemanticsAttributes != MethodSemanticsAttributes.None)
        {
            // An accessor is its property or event.
            var property = declaringType.Properties.FirstOrDefault(x => GetAccessors(x).Contains(method));
            if (property != null)
            {
                return this.GetNode(property);
            }

            var @event = declaringType.Events.FirstOrDefault(x => GetAccessors(x).Contains(method));
            if (@event != null)
            {
                return this.GetNode(@event);
            }
        }

        if (IsDelegate(declaringType) || GeneratedCode.IsPartOfAnotherMember(method) || GeneratedCode.IsDeclaredByCompiler(method))
        {
            return this.GetDeclaredTypeNode(declaringType);
        }

        var memberAssemblyName = SymbolIds.GetAssemblyName(declaringType);
        return this.codeBaseAssemblyNames.Contains(memberAssemblyName)
            ? this.GetMemberNode(memberAssemblyName, SymbolIds.GetMethodId(method), CodeSymbolKind.Method, declaringType)
            : NoNode;
    }

    private int GetNode(PropertyDefinition property)
    {
        var memberAssemblyName = SymbolIds.GetAssemblyName(property.DeclaringType);
        return this.codeBaseAssemblyNames.Contains(memberAssemblyName)
            ? this.GetMemberNode(memberAssemblyName, SymbolIds.GetPropertyId(property.DeclaringType, property.Name, property.Parameters.Select(x => x.ParameterType)), CodeSymbolKind.Property, property.DeclaringType)
            : NoNode;
    }

    private int GetNode(EventDefinition @event)
    {
        var memberAssemblyName = SymbolIds.GetAssemblyName(@event.DeclaringType);
        return this.codeBaseAssemblyNames.Contains(memberAssemblyName)
            ? this.GetMemberNode(memberAssemblyName, SymbolIds.GetEventId(@event.DeclaringType, @event.Name), CodeSymbolKind.Event, @event.DeclaringType)
            : NoNode;
    }

    private int GetNode(FieldDefinition field)
    {
        var declaringType = field.DeclaringType;
        var memberAssemblyName = SymbolIds.GetAssemblyName(declaringType);
        if (!this.codeBaseAssemblyNames.Contains(memberAssemblyName) || GeneratedCode.IsGeneratedType(declaringType))
        {
            return NoNode;
        }

        if (GeneratedCode.GetAutomaticPropertyName(field.Name) is { } propertyName)
        {
            var property = declaringType.Properties.FirstOrDefault(x => x.Name == propertyName);
            return property != null ? this.GetNode(property) : NoNode;
        }

        if (GeneratedCode.HasGeneratedName(field.Name))
        {
            return NoNode;
        }

        if (GeneratedCode.HasCompilerGeneratedAttribute(field) && declaringType.Events.FirstOrDefault(x => x.Name == field.Name) is { } @event)
        {
            return this.GetNode(@event);
        }

        return this.GetMemberNode(memberAssemblyName, SymbolIds.GetFieldId(declaringType, field.Name), CodeSymbolKind.Field, declaringType);
    }

    private sealed class Symbol(SymbolId id, CodeSymbolKind kind)
    {
        public SymbolId Id { get; } = id;

        public CodeSymbolKind Kind { get; } = kind;

        public string Name { get; set; } = string.Empty;

        public string MemberName { get; set; } = string.Empty;

        public int ContainingType { get; set; } = NoNode;

        public int BaseType { get; set; } = NoNode;

        public List<int> Interfaces { get; set; } = new();

        public bool IsDeclared { get; set; }

        public bool IsOverridable { get; set; }
    }
}
