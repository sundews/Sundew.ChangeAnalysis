// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GeneratedCode.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Cecil;

using System;
using System.Linq;
using Mono.Cecil;

/// <summary>
/// Tells what the compiler added to an assembly from what its sources declare.
/// The code of a lambda, a local function, an iterator or an asynchronous method is not in the member that declares it:
/// the compiler moves it to methods and types of its own, which have names that cannot be written in C#.
/// </summary>
internal static class GeneratedCode
{
    /// <summary>
    /// The name of the method that contains the top level statements of a program.
    /// </summary>
    public const string TopLevelEntryPointName = "<Main>$";

    private const string CompilerGeneratedAttributeName = "CompilerGeneratedAttribute";
    private const string CompilerServicesNamespace = "System.Runtime.CompilerServices";
    private const string BackingFieldSuffix = ">k__BackingField";
    private const string LambdaMarker = ">b__";
    private const string LocalFunctionMarker = ">g__";
    private const string BaseCallMarker = ">n__";
    private const string ExtensionBlockPrefix = "<G>$";
    private const string CloneMethodName = "<Clone>$";
    private const string PrintMembersMethodName = "PrintMembers";
    private const char GeneratedNamePrefix = '<';

    public static bool HasCompilerGeneratedAttribute(ICustomAttributeProvider provider)
    {
        return provider.HasCustomAttributes
               && provider.CustomAttributes.Any(x => x.AttributeType.Name == CompilerGeneratedAttributeName && x.AttributeType.Namespace == CompilerServicesNamespace);
    }

    /// <summary>
    /// Gets a value indicating whether the specified type is one the compiler made: a closure, a state machine, an anonymous type or one of its helpers.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if no source declares the type, otherwise <c>false</c>.</returns>
    public static bool IsGeneratedType(TypeDefinition type)
    {
        for (var current = type; current != null; current = current.DeclaringType)
        {
            if (current.Name.Length > 0 && current.Name[0] == GeneratedNamePrefix)
            {
                return true;
            }
        }

        // The class of top level statements is made by the compiler as well, but the statements are its code.
        return HasCompilerGeneratedAttribute(type) && type.Methods.All(x => x.Name != TopLevelEntryPointName);
    }

    /// <summary>
    /// Gets a value indicating whether the specified method contains code of another member: it is a lambda, a local function or a method of a type the compiler made.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns><c>true</c>, if the code of the method belongs to the member that uses it, otherwise <c>false</c>.</returns>
    public static bool IsPartOfAnotherMember(MethodDefinition method)
    {
        return IsGeneratedType(method.DeclaringType)
               || (method.Name.Length > 0 && method.Name[0] == GeneratedNamePrefix
                                         && (method.Name.Contains(LambdaMarker, StringComparison.Ordinal)
                                             || method.Name.Contains(LocalFunctionMarker, StringComparison.Ordinal)
                                             || method.Name.Contains(BaseCallMarker, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Gets a value indicating whether the specified method is a member of an extension block.
    /// Such a member is a static method of the class around the block, and the block is a nested type that declares the member once more for the compiler to find.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns><c>true</c>, if a block of the type of the method declares a member of its name, otherwise <c>false</c>.</returns>
    public static bool IsExtensionBlockMember(MethodDefinition method)
    {
        return method.IsStatic
               && method.DeclaringType.HasNestedTypes
               && method.DeclaringType.NestedTypes.Any(x => x.Name.StartsWith(ExtensionBlockPrefix, StringComparison.Ordinal) && x.Methods.Any(member => member.Name == method.Name));
    }

    /// <summary>
    /// Gets a value indicating whether the specified type is a record, whose declaration declares properties and members that have no declaration of their own.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if the type has the members the compiler declares for a record, otherwise <c>false</c>.</returns>
    public static bool IsRecord(TypeDefinition type)
    {
        return type.Methods.Any(x => x.Name == CloneMethodName || (x.Name == PrintMembersMethodName && HasCompilerGeneratedAttribute(x)));
    }

    /// <summary>
    /// Gets a value indicating whether the compiler declared the specified method for its type, as it does for the members of a record.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns><c>true</c>, if the method has no declaration of its own, otherwise <c>false</c>.</returns>
    public static bool IsDeclaredByCompiler(MethodDefinition method)
    {
        if (method.Name == TopLevelEntryPointName || method.IsConstructor)
        {
            return false;
        }

        return (method.Name.Length > 0 && method.Name[0] == GeneratedNamePrefix) || HasCompilerGeneratedAttribute(method);
    }

    /// <summary>
    /// Gets the name of the property that the specified field stores the value of, if it is the field the compiler declares for an automatic property.
    /// </summary>
    /// <param name="fieldName">The name of the field.</param>
    /// <returns>The name of the property, or <c>null</c>.</returns>
    public static string? GetAutomaticPropertyName(string fieldName)
    {
        return fieldName.Length > BackingFieldSuffix.Length + 1 && fieldName[0] == GeneratedNamePrefix && fieldName.EndsWith(BackingFieldSuffix, StringComparison.Ordinal)
            ? fieldName.Substring(1, fieldName.Length - BackingFieldSuffix.Length - 1)
            : null;
    }

    public static bool HasGeneratedName(string name)
    {
        return name.Length > 0 && name[0] == GeneratedNamePrefix;
    }
}
