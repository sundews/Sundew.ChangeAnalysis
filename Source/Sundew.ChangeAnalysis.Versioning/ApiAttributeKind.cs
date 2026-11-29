// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiAttributeKind.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

/// <summary>
/// The kinds of attributes that the versioning rules tell apart.
/// </summary>
public enum ApiAttributeKind
{
    /// <summary>
    /// An attribute that none of the other kinds covers.
    /// </summary>
    Other,

    /// <summary>
    /// The Flags attribute of an enum.
    /// </summary>
    Flags,

    /// <summary>
    /// The Obsolete attribute, when it gives a warning.
    /// </summary>
    ObsoleteWarning,

    /// <summary>
    /// The Obsolete attribute, when it gives an error.
    /// </summary>
    ObsoleteError,

    /// <summary>
    /// The Experimental attribute.
    /// </summary>
    Experimental,

    /// <summary>
    /// An attribute that makes analyzers warn where the type or member is used, such as RequiresUnreferencedCode, RequiresDynamicCode and RequiresPreviewFeatures.
    /// </summary>
    RequiresCapability,

    /// <summary>
    /// An attribute that the compiler acts on where the type or member is used, such as CollectionBuilder, InterpolatedStringHandler, SetsRequiredMembers and the caller information attributes.
    /// </summary>
    CompileTime,

    /// <summary>
    /// An attribute that serializers or binders read, such as DataContract, DataMember, JsonPropertyName, JsonConverter and TypeConverter.
    /// </summary>
    Serialization,

    /// <summary>
    /// The InlineArray attribute of a struct.
    /// </summary>
    InlineArray,

    /// <summary>
    /// The OverloadResolutionPriority attribute.
    /// </summary>
    OverloadResolutionPriority,

    /// <summary>
    /// An attribute without a meaning for the contract, which debuggers, analyzers and other tools read, such as DebuggerDisplay, EditorBrowsable and GeneratedCode.
    /// </summary>
    Tooling,
}
