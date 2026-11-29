// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DeclarationKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Declarations;

/// <summary>
/// The kinds of declarations that a file is split into.
/// </summary>
public enum DeclarationKind : byte
{
    /// <summary>
    /// The declaration of a type without its members, or a delegate.
    /// </summary>
    Type,

    /// <summary>
    /// A method.
    /// </summary>
    Method,

    /// <summary>
    /// A constructor, a static constructor or a finalizer.
    /// </summary>
    Constructor,

    /// <summary>
    /// An operator or a conversion operator.
    /// </summary>
    Operator,

    /// <summary>
    /// A property.
    /// </summary>
    Property,

    /// <summary>
    /// An indexer.
    /// </summary>
    Indexer,

    /// <summary>
    /// An event.
    /// </summary>
    Event,

    /// <summary>
    /// A field or a constant.
    /// </summary>
    Field,

    /// <summary>
    /// A member of an enum.
    /// </summary>
    EnumMember,

    /// <summary>
    /// The top level statements of a file.
    /// </summary>
    TopLevelStatements,

    /// <summary>
    /// The attributes of a file that apply to the assembly or the module.
    /// </summary>
    AssemblyAttributes,

    /// <summary>
    /// The using directives and the extern aliases of a file. They declare nothing, and decide what the names in the declarations of the file stand for.
    /// </summary>
    UsingDirectives,
}
