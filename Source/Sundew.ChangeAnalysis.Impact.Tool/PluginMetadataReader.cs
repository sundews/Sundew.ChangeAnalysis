// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PluginMetadataReader.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Plugins;

/// <summary>
/// Reads the plugins that an assembly declares from its metadata, without loading it, so that no code of an assembly runs before its plugin is chosen.
/// </summary>
internal static class PluginMetadataReader
{
    private const string SystemType = "System.Type";
    private static readonly string ChangeSourceAttributeName = typeof(ChangeSourcePluginAttribute).FullName!;
    private static readonly string EntryPointAttributeName = typeof(EntryPointPluginAttribute).FullName!;

    /// <summary>
    /// Reads the plugins that the specified file declares.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The plugins, none when the file is not a .NET assembly or declares none.</returns>
    public static ImmutableArray<PluginDeclaration> Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var peReader = new PEReader(stream);
            if (!peReader.HasMetadata)
            {
                return [];
            }

            var reader = peReader.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                return [];
            }

            var assemblyName = reader.GetString(reader.GetAssemblyDefinition().Name);
            var declarations = ImmutableArray.CreateBuilder<PluginDeclaration>();
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(handle);
                var attributeName = GetTypeName(reader, attribute.Constructor);
                var kind = attributeName == ChangeSourceAttributeName ? PluginKind.ChangeSource : attributeName == EntryPointAttributeName ? PluginKind.EntryPoint : (PluginKind?)null;
                if (kind == null)
                {
                    continue;
                }

                var arguments = attribute.DecodeValue(TypeNameProvider.Instance).FixedArguments;
                if (arguments.Length < 2 || arguments[0].Value is not string name || arguments[1].Value is not string serializedTypeName)
                {
                    continue;
                }

                var frameworkAssemblyName = kind == PluginKind.EntryPoint && arguments.Length > 2 ? arguments[2].Value as string : null;
                declarations.Add(new PluginDeclaration(kind.Value, name, serializedTypeName.Split(',')[0].Trim(), GetAssemblyName(serializedTypeName) ?? assemblyName, assemblyName, frameworkAssemblyName));
            }

            return declarations.ToImmutable();
        }
        catch (BadImageFormatException)
        {
            // A native library is not a plugin.
            return [];
        }
    }

    private static string? GetAssemblyName(string serializedTypeName)
    {
        // A type of the assembly that has the attribute is written without its assembly, one of another assembly with it.
        var parts = serializedTypeName.Split(',');
        return parts.Length > 1 ? parts[1].Trim() : null;
    }

    private static string? GetTypeName(MetadataReader reader, EntityHandle constructor)
    {
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                var parent = reader.GetMemberReference((MemberReferenceHandle)constructor).Parent;
                if (parent.Kind != HandleKind.TypeReference)
                {
                    return null;
                }

                var typeReference = reader.GetTypeReference((TypeReferenceHandle)parent);
                return reader.GetString(typeReference.Namespace) + "." + reader.GetString(typeReference.Name);
            case HandleKind.MethodDefinition:
                var typeDefinition = reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType());
                return reader.GetString(typeDefinition.Namespace) + "." + reader.GetString(typeDefinition.Name);
            default:
                return null;
        }
    }

    /// <summary>
    /// Gives the types of the arguments of an attribute as their names, which is all that is needed to read a string and a type.
    /// </summary>
    private sealed class TypeNameProvider : ICustomAttributeTypeProvider<string>
    {
        public static TypeNameProvider Instance { get; } = new();

        public string GetPrimitiveType(PrimitiveTypeCode typeCode)
        {
            return typeCode.ToString();
        }

        public string GetSystemType()
        {
            return SystemType;
        }

        public string GetSZArrayType(string elementType)
        {
            return elementType + "[]";
        }

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var typeDefinition = reader.GetTypeDefinition(handle);
            return reader.GetString(typeDefinition.Namespace) + "." + reader.GetString(typeDefinition.Name);
        }

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var typeReference = reader.GetTypeReference(handle);
            return reader.GetString(typeReference.Namespace) + "." + reader.GetString(typeReference.Name);
        }

        public string GetTypeFromSerializedName(string name)
        {
            return name;
        }

        public PrimitiveTypeCode GetUnderlyingEnumType(string type)
        {
            // The plugin attributes have no enum arguments, so an attribute that has one is not a plugin attribute.
            throw new BadImageFormatException($"The attribute has an argument of the enum '{type}'.");
        }

        public bool IsSystemType(string type)
        {
            return type == SystemType;
        }
    }
}
