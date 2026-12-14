// --------------------------------------------------------------------------------------------------------------------
// <copyright file="VersioningRules.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using Microsoft.CodeAnalysis;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// The rules that give a change its level, and the rule that each difference of the public API falls under.
/// The ids tell the level a rule has by default: MA is major, MI is minor, PA is patch and NO is none.
/// A level follows from what a change can do to a consumer of the last release.
/// </summary>
public static class VersioningRules
{
    private const string CheckedOperatorPrefix = "op_Checked";

    /// <summary>
    /// Gets the rule for a target framework that is dropped.
    /// </summary>
    public static VersioningRule TargetFrameworkDropped { get; } = new("MA01", ChangeLevel.Major, "A target framework is dropped, or replaced by one that is not compatible with it.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for an assembly that is renamed or removed.
    /// </summary>
    public static VersioningRule AssemblyRemoved { get; } = new("MA02", ChangeLevel.Major, "An assembly is renamed or removed from the package.", Breaks.Binary);

    /// <summary>
    /// Gets the rule for a strong name key that changes.
    /// </summary>
    public static VersioningRule StrongNameChanged { get; } = new("MA03", ChangeLevel.Major, "The strong name key is changed, added or removed.", Breaks.Binary);

    /// <summary>
    /// Gets the rule for a dependency of the public API that is raised to a new major version.
    /// </summary>
    public static VersioningRule ApiDependencyRaisedToNewMajor { get; } = new("MA04", ChangeLevel.Major, "A dependency whose types appear in the public API is raised to a new major version whose own public API has major changes, or whose two versions are not found to compare.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a type that is removed.
    /// </summary>
    public static VersioningRule TypeRemoved { get; } = new("MA05", ChangeLevel.Major, "A public type is removed, renamed or moved to another namespace without a type forward.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a type whose visibility is reduced.
    /// </summary>
    public static VersioningRule TypeVisibilityReduced { get; } = new("MA06", ChangeLevel.Major, "The visibility of a type is reduced.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a type that becomes a type of another kind.
    /// </summary>
    public static VersioningRule TypeKindChanged { get; } = new("MA07", ChangeLevel.Major, "The kind of a type changes: class, struct, interface, enum, delegate, ref struct or union; a record becomes a non-record.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a struct that is no longer readonly.
    /// </summary>
    public static VersioningRule StructReadOnlyRemoved { get; } = new("MA08", ChangeLevel.Major, "readonly is removed from a struct or from one of its members.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a class that consumers can no longer derive from or create.
    /// </summary>
    public static VersioningRule ClassClosedToConsumers { get; } = new("MA09", ChangeLevel.Major, "A class that could be derived from is sealed or made static; a class that could be created is made abstract.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a base class that is removed.
    /// </summary>
    public static VersioningRule BaseClassRemoved { get; } = new("MA10", ChangeLevel.Major, "A base class is removed from the hierarchy of a type.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for an interface that is removed from a type.
    /// </summary>
    public static VersioningRule InterfaceRemoved { get; } = new("MA11", ChangeLevel.Major, "An interface is removed from a type, unless a remaining base type or interface still brings it.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for an interface that gains a base interface.
    /// </summary>
    public static VersioningRule BaseInterfaceAdded { get; } = new("MA12", ChangeLevel.Major, "An interface gains a base interface.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for an enum whose underlying type changes.
    /// </summary>
    public static VersioningRule EnumUnderlyingTypeChanged { get; } = new("MA13", ChangeLevel.Major, "The underlying type of an enum changes.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for an enum that gains or loses the Flags attribute.
    /// </summary>
    public static VersioningRule FlagsChanged { get; } = new("MA14", ChangeLevel.Major, "[Flags] is added to or removed from an enum.", Breaks.Behavior);

    /// <summary>
    /// Gets the rule for a struct whose fields break the code that uses it.
    /// </summary>
    public static VersioningRule StructFieldsChanged { get; } = new("MA15", ChangeLevel.Major, "A struct gains its first non-public field, or a field that makes an unmanaged struct managed.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a union or a closed hierarchy whose cases change.
    /// </summary>
    public static VersioningRule ExhaustiveCasesChanged { get; } = new("MA16", ChangeLevel.Major, "A case type is added to or removed from a union; a type is added to or removed from a closed hierarchy; closed is added or removed.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a case that is added to a type or enum that an attribute marks as exhaustive.
    /// </summary>
    public static VersioningRule MarkedCaseAdded { get; } = new("MA17", ChangeLevel.Major, "A case is added to a type or enum that an attribute marks as exhaustive, by default [DiscriminatedUnion].", Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that is removed.
    /// </summary>
    public static VersioningRule MemberRemoved { get; } = new("MA18", ChangeLevel.Major, "A public or protected member is removed or renamed. That includes one accessor of a property, an enum member, and the parameterless constructor a class loses when it declares its first constructor.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member whose visibility is reduced.
    /// </summary>
    public static VersioningRule MemberVisibilityReduced { get; } = new("MA19", ChangeLevel.Major, "The visibility of a member or of one accessor is reduced.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that consumers override and whose visibility is expanded.
    /// </summary>
    public static VersioningRule OverridableMemberVisibilityExpanded { get; } = new("MA20", ChangeLevel.Major, "The visibility of a virtual or abstract member is expanded, so overrides in consumers stop compiling.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that becomes static or is no longer static.
    /// </summary>
    public static VersioningRule StaticChanged { get; } = new("MA21", ChangeLevel.Major, "static is added to or removed from a member.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that consumers have to override from now on.
    /// </summary>
    public static VersioningRule MemberMadeAbstract { get; } = new("MA22", ChangeLevel.Major, "A member becomes abstract, or an abstract member is added to a class that can be derived from.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that consumers can no longer override.
    /// </summary>
    public static VersioningRule VirtualRemoved { get; } = new("MA23", ChangeLevel.Major, "virtual is removed from a member, an abstract member becomes non-virtual, or an override is sealed.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that becomes virtual.
    /// </summary>
    public static VersioningRule VirtualAdded { get; } = new("MA24", ChangeLevel.Major, "virtual is added to a member.", Breaks.Binary);

    /// <summary>
    /// Gets the rule for an interface member that consumers have to implement from now on.
    /// </summary>
    public static VersioningRule InterfaceMemberWithoutImplementationAdded { get; } = new("MA25", ChangeLevel.Major, "An interface gains a member without a default implementation; a default interface member is sealed.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a constant whose value changes.
    /// </summary>
    public static VersioningRule ConstantValueChanged { get; } = new("MA26", ChangeLevel.Major, "The value of a constant or of an enum member changes, also when an enum member without a value shifts.", Breaks.Binary);

    /// <summary>
    /// Gets the rule for a constant that becomes a field, or the reverse.
    /// </summary>
    public static VersioningRule ConstChanged { get; } = new("MA27", ChangeLevel.Major, "const becomes static readonly, or the reverse.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a field that becomes a property, or the reverse.
    /// </summary>
    public static VersioningRule FieldOrPropertyChanged { get; } = new("MA28", ChangeLevel.Major, "A field becomes a property, or the reverse.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a field that becomes readonly, or a field of a mutable value type that is no longer readonly.
    /// </summary>
    public static VersioningRule FieldReadOnlyChanged { get; } = new("MA29", ChangeLevel.Major, "readonly is added to a field, or removed from a field of a mutable value type.", Breaks.Source | Breaks.Behavior);

    /// <summary>
    /// Gets the rule for a property that changes between set and init, or that becomes required.
    /// </summary>
    public static VersioningRule InitOrRequiredChanged { get; } = new("MA30", ChangeLevel.Major, "set becomes init, or the reverse; required is added to a property or field; a required property or field is added.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a conversion that changes between implicit and explicit.
    /// </summary>
    public static VersioningRule ConversionKindChanged { get; } = new("MA31", ChangeLevel.Major, "A conversion changes between implicit and explicit; a checked operator is removed.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member whose type changes.
    /// </summary>
    public static VersioningRule MemberTypeChanged { get; } = new("MA32", ChangeLevel.Major, "The type of a field, property, event, indexer or return value changes.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member whose parameters change.
    /// </summary>
    public static VersioningRule ParametersChanged { get; } = new("MA33", ChangeLevel.Major, "Parameters are added, removed, reordered or change type. An added optional parameter still breaks compiled callers.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a parameter that is passed in another way.
    /// </summary>
    public static VersioningRule ParameterRefKindChanged { get; } = new("MA34", ChangeLevel.Major, "ref, out or in is added to or removed from a parameter; in becomes ref readonly; ref becomes ref readonly on a virtual or interface member; scoped is removed.", Breaks.Binary | Breaks.Source | Breaks.Warning);

    /// <summary>
    /// Gets the rule for a parameter that is renamed.
    /// </summary>
    public static VersioningRule ParameterRenamed { get; } = new("MA35", ChangeLevel.Major, "A parameter is renamed, also when only its case changes.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a parameter whose default value is removed or changed.
    /// </summary>
    public static VersioningRule ParameterDefaultValueChanged { get; } = new("MA36", ChangeLevel.Major, "The default value of a parameter is removed or changed.", Breaks.Source | Breaks.Behavior);

    /// <summary>
    /// Gets the rule for a parameter that is no longer a params parameter.
    /// </summary>
    public static VersioningRule ParamsRemoved { get; } = new("MA37", ChangeLevel.Major, "params is removed, or the collection type of a params parameter changes.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a member that returns a reference in another way.
    /// </summary>
    public static VersioningRule RefReturnChanged { get; } = new("MA38", ChangeLevel.Major, "A ref return becomes ref readonly; a ref readonly return becomes ref on a virtual or interface member.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a method that is no longer an extension method.
    /// </summary>
    public static VersioningRule ExtensionThisRemoved { get; } = new("MA39", ChangeLevel.Major, "this is removed from the first parameter of an extension method.", Breaks.Source);

    /// <summary>
    /// Gets the rule for an overload whose priority changes.
    /// </summary>
    public static VersioningRule OverloadResolutionPriorityChanged { get; } = new("MA40", ChangeLevel.Major, "[OverloadResolutionPriority] is added to an existing overload, or its value changes.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a signature whose tuple element names change.
    /// </summary>
    public static VersioningRule TupleElementNamesChanged { get; } = new("MA41", ChangeLevel.Major, "The names of tuple elements in a signature change.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a type or method whose type parameters change.
    /// </summary>
    public static VersioningRule TypeParametersChanged { get; } = new("MA42", ChangeLevel.Major, "A type parameter is added, removed or reordered.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a type parameter whose constraints are tightened.
    /// </summary>
    public static VersioningRule ConstraintTightened { get; } = new("MA43", ChangeLevel.Major, "A constraint is added or tightened; allows ref struct is removed; a constraint of a virtual or interface method is removed.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a type parameter whose variance is removed or reversed.
    /// </summary>
    public static VersioningRule VarianceRemoved { get; } = new("MA44", ChangeLevel.Major, "Variance is removed or reversed on a type parameter of an interface or delegate.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for nullability that is tightened.
    /// </summary>
    public static VersioningRule NullabilityTightened { get; } = new("MA45", ChangeLevel.Major, "Nullability is tightened: a parameter stops accepting null, or a return value, property, field or out parameter starts to allow it. Also through [NotNull], [MaybeNull], [NotNullWhen] and the like, and in either direction for a virtual or interface member.", Breaks.Warning);

    /// <summary>
    /// Gets the rule for API that becomes an error to use.
    /// </summary>
    public static VersioningRule ObsoleteErrorOrExperimentalAdded { get; } = new("MA46", ChangeLevel.Major, "[Obsolete] is added with error: true; [Experimental] is added to stable API.", Breaks.Source);

    /// <summary>
    /// Gets the rule for an attribute that makes analyzers warn in the code of consumers.
    /// </summary>
    public static VersioningRule ConsumerWarningAdded { get; } = new("MA47", ChangeLevel.Major, "An attribute that makes analyzers warn in consumer code is added: [RequiresUnreferencedCode], [RequiresDynamicCode], [RequiresPreviewFeatures], [UnsupportedOSPlatform]; [SupportedOSPlatform] is narrowed.", Breaks.Warning);

    /// <summary>
    /// Gets the rule for an attribute that the code of consumers compiles against and that is removed or narrowed.
    /// </summary>
    public static VersioningRule CompileTimeAttributeRemoved { get; } = new("MA48", ChangeLevel.Major, "An attribute that consumer code compiles against is removed or narrowed: [AttributeUsage], [CollectionBuilder], [InterpolatedStringHandler], [SetsRequiredMembers], the caller information attributes.", Breaks.Source);

    /// <summary>
    /// Gets the rule for a serialization or binding attribute that is removed or changed.
    /// </summary>
    public static VersioningRule SerializationAttributeChanged { get; } = new("MA49", ChangeLevel.Major, "A serialization or binding attribute is removed or its arguments change: [Serializable], [DataContract], [DataMember], [JsonPropertyName], [JsonConverter], [TypeConverter].", Breaks.Behavior);

    /// <summary>
    /// Gets the rule for a struct whose layout changes.
    /// </summary>
    public static VersioningRule LayoutChanged { get; } = new("MA50", ChangeLevel.Major, "A layout attribute changes on a public struct: [StructLayout], [FieldOffset], [InlineArray].", Breaks.Binary);

    /// <summary>
    /// Gets the rule for a package that is removed from packages that were released before and share their version.
    /// </summary>
    public static VersioningRule PackageRemoved { get; } = new("MA51", ChangeLevel.Major, "A package that was released with packages that share their version is no longer packed: its project was deleted, made not packable or packs another id.", Breaks.Binary | Breaks.Source);

    /// <summary>
    /// Gets the rule for a target framework that is added.
    /// </summary>
    public static VersioningRule TargetFrameworkAdded { get; } = new("MI01", ChangeLevel.Minor, "A target framework is added.");

    /// <summary>
    /// Gets the rule for a dependency that is added, removed or raised to a new major version without being part of the public API.
    /// </summary>
    public static VersioningRule DependencyChanged { get; } = new("MI02", ChangeLevel.Minor, "A dependency is added, removed or lowered, its range of versions changes otherwise, or it starts or stops being compiled against; a dependency is raised to a new major version whose types are not in the public API, or whose own public API has no major change.");

    /// <summary>
    /// Gets the rule for a type that is added.
    /// </summary>
    public static VersioningRule TypeAdded { get; } = new("MI03", ChangeLevel.Minor, "A public type is added, also a nested one or one forwarded in.");

    /// <summary>
    /// Gets the rule for a type or member whose visibility is expanded.
    /// </summary>
    public static VersioningRule VisibilityExpanded { get; } = new("MI04", ChangeLevel.Minor, "The visibility of a type or of a non-virtual member is expanded.");

    /// <summary>
    /// Gets the rule for a class or member that consumers can derive from, create or override from now on.
    /// </summary>
    public static VersioningRule InheritanceOpened { get; } = new("MI05", ChangeLevel.Minor, "A class is unsealed; abstract or static is removed from a class; an abstract member becomes virtual; sealed is removed from an override.");

    /// <summary>
    /// Gets the rule for an interface or a base class that is added to a type.
    /// </summary>
    public static VersioningRule InterfaceOrBaseClassAdded { get; } = new("MI06", ChangeLevel.Minor, "An interface is added to a type; a base class is inserted without new abstract members.");

    /// <summary>
    /// Gets the rule for a struct or a member of a struct that becomes readonly.
    /// </summary>
    public static VersioningRule ReadOnlyAdded { get; } = new("MI07", ChangeLevel.Minor, "A struct becomes readonly, or its members do.");

    /// <summary>
    /// Gets the rule for a class that becomes a record.
    /// </summary>
    public static VersioningRule ClassBecameRecord { get; } = new("MI08", ChangeLevel.Minor, "A class becomes a record.");

    /// <summary>
    /// Gets the rule for a member that is added to a class or struct.
    /// </summary>
    public static VersioningRule MemberAdded { get; } = new("MI09", ChangeLevel.Minor, "A member is added to a class or struct: method, overload, constructor, property, accessor, indexer, event, field, constant, operator, conversion.");

    /// <summary>
    /// Gets the rule for an enum member that is added.
    /// </summary>
    public static VersioningRule EnumMemberAdded { get; } = new("MI10", ChangeLevel.Minor, "An enum member is added and no existing value changes.");

    /// <summary>
    /// Gets the rule for an interface member that is added and that consumers do not have to implement.
    /// </summary>
    public static VersioningRule InterfaceMemberWithImplementationAdded { get; } = new("MI11", ChangeLevel.Minor, "An interface gains a static non-abstract member, or a member with a default implementation.");

    /// <summary>
    /// Gets the rule for an override that returns a more derived type.
    /// </summary>
    public static VersioningRule OverrideReturnsMoreDerivedType { get; } = new("MI12", ChangeLevel.Minor, "An override returns a more derived type.");

    /// <summary>
    /// Gets the rule for a signature that accepts more than before.
    /// </summary>
    public static VersioningRule SignatureLoosened { get; } = new("MI13", ChangeLevel.Minor, "params is added; a default value is added to an existing parameter; ref becomes ref readonly on a member that is not virtual; this is added to a first parameter; scoped is added; required is removed.");

    /// <summary>
    /// Gets the rule for a reference or field that can be written to from now on.
    /// </summary>
    public static VersioningRule RefReadOnlyLoosened { get; } = new("MI14", ChangeLevel.Minor, "A ref readonly return becomes ref on a non-virtual member; readonly is removed from a field that is not a mutable value type.");

    /// <summary>
    /// Gets the rule for a type parameter that accepts more than before.
    /// </summary>
    public static VersioningRule ConstraintLoosened { get; } = new("MI15", ChangeLevel.Minor, "A constraint of a type or of a method that is not virtual is removed or loosened; allows ref struct is added; variance is added.");

    /// <summary>
    /// Gets the rule for nullability that is loosened.
    /// </summary>
    public static VersioningRule NullabilityLoosened { get; } = new("MI16", ChangeLevel.Minor, "Nullability is loosened: a parameter starts to accept null, or a return value stops allowing it; annotations are added where there were none.");

    /// <summary>
    /// Gets the rule for API that becomes obsolete with a warning.
    /// </summary>
    public static VersioningRule ObsoleteWarningAdded { get; } = new("MI17", ChangeLevel.Minor, "[Obsolete] is added as a warning.");

    /// <summary>
    /// Gets the rule for a change of experimental API.
    /// </summary>
    public static VersioningRule ExperimentalApiChanged { get; } = new("MI18", ChangeLevel.Minor, "[Experimental] is removed; anything changes inside API marked [Experimental], also a removal.");

    /// <summary>
    /// Gets the rule for an attribute that enables new code of consumers.
    /// </summary>
    public static VersioningRule EnablingAttributeAdded { get; } = new("MI19", ChangeLevel.Minor, "An attribute that enables new consumer code is added, such as [CollectionBuilder]; platform support is widened.");

    /// <summary>
    /// Gets the rule for an attribute that no other rule covers.
    /// </summary>
    public static VersioningRule OtherAttributeChanged { get; } = new("MI20", ChangeLevel.Minor, "Any other attribute on public API is added, removed or changed.");

    /// <summary>
    /// Gets the rule for a package that is added to packages that were released before and share their version.
    /// </summary>
    public static VersioningRule PackageAdded { get; } = new("MI21", ChangeLevel.Minor, "A package is added to packages that were released before and share their version.");

    /// <summary>
    /// Gets the rule for a body that changes.
    /// </summary>
    public static VersioningRule BodyChanged { get; } = new("PA01", ChangeLevel.Patch, "Bodies change: methods, constructors, accessors, operators, static constructors, and initializers that are not constants.");

    /// <summary>
    /// Gets the rule for a change of what is not public API.
    /// </summary>
    public static VersioningRule NonPublicChanged { get; } = new("PA02", ChangeLevel.Patch, "Anything that is not public API is added, removed or changed: private, internal, private protected and file declarations, and protected members of a class that cannot be derived from.");

    /// <summary>
    /// Gets the rule for an override that is added or removed.
    /// </summary>
    public static VersioningRule OverrideChanged { get; } = new("PA03", ChangeLevel.Patch, "An override is added or removed while the base member stays.");

    /// <summary>
    /// Gets the rule for API that is written differently.
    /// </summary>
    public static VersioningRule SameApiWrittenDifferently { get; } = new("PA04", ChangeLevel.Patch, "The same API is written differently: an auto-property as a full property, an expression body as a block, a primary constructor as an explicit one, an extension method inside an extension block, a declaration in another file or part.");

    /// <summary>
    /// Gets the rule for a modifier that changes nothing for consumers.
    /// </summary>
    public static VersioningRule ModifierWithoutEffectChanged { get; } = new("PA05", ChangeLevel.Patch, "sealed or abstract is added to a class without accessible constructors; async is added or removed with the same return type.");

    /// <summary>
    /// Gets the rule for an attribute without a meaning for the contract.
    /// </summary>
    public static VersioningRule ToolingAttributeChanged { get; } = new("PA06", ChangeLevel.Patch, "An attribute without contract meaning changes: [DebuggerDisplay], [MethodImpl], [SuppressMessage], [ExcludeFromCodeCoverage], [EditorBrowsable], [GeneratedCode].");

    /// <summary>
    /// Gets the rule for documentation and other packed files that change.
    /// </summary>
    public static VersioningRule PackedFilesChanged { get; } = new("PA07", ChangeLevel.Patch, "Documentation comments, the README, other packed files or package metadata change.");

    /// <summary>
    /// Gets the rule for a dependency that is raised within its major version.
    /// </summary>
    public static VersioningRule DependencyRaisedWithinMajor { get; } = new("PA08", ChangeLevel.Patch, "A dependency is raised within the same major version; analyzers and build-only references change.");

    /// <summary>
    /// Gets the rule for a build file that changes in a way the analysis cannot read.
    /// </summary>
    public static VersioningRule BuildFileChanged { get; } = new("PA09", ChangeLevel.Patch, "A project file or shared build file changes in a way the analysis cannot read. Reported as not analyzed.");

    /// <summary>
    /// Gets the rule for resources or using directives that change.
    /// </summary>
    public static VersioningRule ResourcesOrUsingsChanged { get; } = new("PA10", ChangeLevel.Patch, "Embedded resources or using directives change, and the API comparison shows no difference.");

    /// <summary>
    /// Gets the rule for a change of a shipped project that the analysis cannot read.
    /// </summary>
    public static VersioningRule UnanalyzedFileChanged { get; } = new("PA11", ChangeLevel.Patch, "A file in the directory of a shipped project that is neither a C# source nor a packed file changes, or a directory with its sources, such as a submodule. Reported as not analyzed.");

    /// <summary>
    /// Gets the rule for a change that the compiler does not see.
    /// </summary>
    public static VersioningRule FormattingChanged { get; } = new("NO01", ChangeLevel.None, "Whitespace, formatting, comments that are not documentation, #region, and code that #if disables for every built framework.");

    /// <summary>
    /// Gets the rule for a change of files that do not ship.
    /// </summary>
    public static VersioningRule UnshippedFilesChanged { get; } = new("NO02", ChangeLevel.None, "Files outside the shipped projects: tests, benchmarks, samples, CI workflows, solution files, .editorconfig.");

    /// <summary>
    /// Gets the rule for a dependency on a package that shares the version, which changes with the version alone.
    /// </summary>
    public static VersioningRule DependencyRaisedWithPackage { get; } = new("NO03", ChangeLevel.None, "A dependency on a package of the same repository, which shares the version, is raised from the version of the base to the new version within the same major version.");

    /// <summary>
    /// Gets all rules, ordered by level from major to none and by id.
    /// </summary>
    public static ValueArray<VersioningRule> All { get; } = new[]
    {
        TargetFrameworkDropped, AssemblyRemoved, StrongNameChanged, ApiDependencyRaisedToNewMajor,
        TypeRemoved, TypeVisibilityReduced, TypeKindChanged, StructReadOnlyRemoved,
        ClassClosedToConsumers, BaseClassRemoved, InterfaceRemoved, BaseInterfaceAdded,
        EnumUnderlyingTypeChanged, FlagsChanged, StructFieldsChanged, ExhaustiveCasesChanged,
        MarkedCaseAdded, MemberRemoved, MemberVisibilityReduced, OverridableMemberVisibilityExpanded,
        StaticChanged, MemberMadeAbstract, VirtualRemoved, VirtualAdded,
        InterfaceMemberWithoutImplementationAdded, ConstantValueChanged, ConstChanged, FieldOrPropertyChanged,
        FieldReadOnlyChanged, InitOrRequiredChanged, ConversionKindChanged, MemberTypeChanged,
        ParametersChanged, ParameterRefKindChanged, ParameterRenamed, ParameterDefaultValueChanged,
        ParamsRemoved, RefReturnChanged, ExtensionThisRemoved, OverloadResolutionPriorityChanged,
        TupleElementNamesChanged, TypeParametersChanged, ConstraintTightened, VarianceRemoved,
        NullabilityTightened, ObsoleteErrorOrExperimentalAdded, ConsumerWarningAdded, CompileTimeAttributeRemoved,
        SerializationAttributeChanged, LayoutChanged, PackageRemoved, TargetFrameworkAdded, DependencyChanged,
        TypeAdded, VisibilityExpanded, InheritanceOpened, InterfaceOrBaseClassAdded,
        ReadOnlyAdded, ClassBecameRecord, MemberAdded, EnumMemberAdded,
        InterfaceMemberWithImplementationAdded, OverrideReturnsMoreDerivedType, SignatureLoosened, RefReadOnlyLoosened,
        ConstraintLoosened, NullabilityLoosened, ObsoleteWarningAdded, ExperimentalApiChanged,
        EnablingAttributeAdded, OtherAttributeChanged, PackageAdded, BodyChanged, NonPublicChanged,
        OverrideChanged, SameApiWrittenDifferently, ModifierWithoutEffectChanged, ToolingAttributeChanged,
        PackedFilesChanged, DependencyRaisedWithinMajor, BuildFileChanged, ResourcesOrUsingsChanged, UnanalyzedFileChanged,
        FormattingChanged, UnshippedFilesChanged, DependencyRaisedWithPackage,
    };

    /// <summary>
    /// Gets the rule that a difference of the public API falls under.
    /// A difference in API that the base marked as experimental is at most a minor change, because the consumers of such API have accepted that it changes.
    /// </summary>
    /// <param name="difference">The difference.</param>
    /// <returns>The rule.</returns>
    public static VersioningRule GetRule(ApiDifference difference)
    {
        var rule = GetRuleOf(difference);
        return difference.IsExperimental && rule.Level == ChangeLevel.Major ? ExperimentalApiChanged : rule;
    }

    /// <summary>
    /// Gets the rule that a difference of a package falls under: of its frameworks, its assemblies, its dependencies, its other files or its metadata.
    /// An assembly that was added counts as the types it adds.
    /// </summary>
    /// <param name="difference">The difference.</param>
    /// <returns>The rule.</returns>
    public static VersioningRule GetRule(PackageDifference difference)
    {
        return difference switch
        {
            PackageDifference.FrameworkDropped => TargetFrameworkDropped,
            PackageDifference.FrameworkAdded => TargetFrameworkAdded,
            PackageDifference.AssemblyRemoved => AssemblyRemoved,
            PackageDifference.AssemblyAdded => TypeAdded,
            PackageDifference.DependencyAdded { Dependency.Kind: PackageDependencyKind.BuildOnly } => DependencyRaisedWithinMajor,
            PackageDifference.DependencyAdded => DependencyChanged,
            PackageDifference.DependencyRemoved { Dependency.Kind: PackageDependencyKind.BuildOnly } => DependencyRaisedWithinMajor,
            PackageDifference.DependencyRemoved => DependencyChanged,
            PackageDifference.DependencyChanged { Change: DependencyChange.RaisedWithPackage } => DependencyRaisedWithPackage,
            PackageDifference.DependencyChanged { Change: DependencyChange.RaisedToNewMajor, IsInPublicApi: true, DependencyApiLevel: null or ChangeLevel.Major } => ApiDependencyRaisedToNewMajor,
            PackageDifference.DependencyChanged { Change: DependencyChange.RaisedWithinMajor or DependencyChange.BuildOnlyChanged } => DependencyRaisedWithinMajor,
            PackageDifference.DependencyChanged => DependencyChanged,
            PackageDifference.PackedFileChanged => PackedFilesChanged,
            PackageDifference.MetadataChanged => PackedFilesChanged,
        };
    }

    private static VersioningRule GetRuleOf(ApiDifference difference)
    {
        return difference switch
        {
            ApiDifference.AssemblyRenamed => AssemblyRemoved,
            ApiDifference.StrongNameChanged => StrongNameChanged,
            ApiDifference.TypeRemoved => TypeRemoved,
            ApiDifference.TypeAdded => TypeAdded,
            ApiDifference.VisibilityReduced { After: INamedTypeSymbol } => TypeVisibilityReduced,
            ApiDifference.VisibilityReduced => MemberVisibilityReduced,
            ApiDifference.VisibilityExpanded { BreaksOverrides: true } => OverridableMemberVisibilityExpanded,
            ApiDifference.VisibilityExpanded => VisibilityExpanded,
            ApiDifference.TypeKindChanged { OldKind: ApiTypeKind.Class, NewKind: ApiTypeKind.Record } => ClassBecameRecord,
            ApiDifference.TypeKindChanged => TypeKindChanged,
            ApiDifference.TypeModifierChanged typeModifierChanged => GetRuleOf(typeModifierChanged),
            ApiDifference.BaseTypeRemoved => BaseClassRemoved,
            ApiDifference.BaseTypeAdded => InterfaceOrBaseClassAdded,
            ApiDifference.InterfaceRemoved => InterfaceRemoved,
            ApiDifference.InterfaceAdded { Type.TypeKind: TypeKind.Interface } => BaseInterfaceAdded,
            ApiDifference.InterfaceAdded => InterfaceOrBaseClassAdded,
            ApiDifference.EnumUnderlyingTypeChanged => EnumUnderlyingTypeChanged,
            ApiDifference.StructFieldsChanged => StructFieldsChanged,
            ApiDifference.CaseAdded { Kind: ApiCaseKind.Marked } => MarkedCaseAdded,
            ApiDifference.CaseAdded => ExhaustiveCasesChanged,
            ApiDifference.CaseRemoved => ExhaustiveCasesChanged,
            ApiDifference.LayoutChanged => LayoutChanged,
            ApiDifference.SerializableChanged { IsAdded: false } => SerializationAttributeChanged,
            ApiDifference.SerializableChanged => OtherAttributeChanged,
            ApiDifference.MemberRemoved { Member: IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator, Name: var name } } when name.StartsWith(CheckedOperatorPrefix, System.StringComparison.Ordinal) => ConversionKindChanged,
            ApiDifference.MemberRemoved => MemberRemoved,
            ApiDifference.MemberAdded { MustBeSet: true } => InitOrRequiredChanged,
            ApiDifference.MemberAdded { MustBeImplemented: true, Member.ContainingType.TypeKind: TypeKind.Interface } => InterfaceMemberWithoutImplementationAdded,
            ApiDifference.MemberAdded { MustBeImplemented: true } => MemberMadeAbstract,
            ApiDifference.MemberAdded { Member.ContainingType.TypeKind: TypeKind.Interface } => InterfaceMemberWithImplementationAdded,
            ApiDifference.MemberAdded { Member.ContainingType.TypeKind: TypeKind.Enum } => EnumMemberAdded,
            ApiDifference.MemberAdded => MemberAdded,
            ApiDifference.OverrideChanged => OverrideChanged,
            ApiDifference.MemberKindChanged => FieldOrPropertyChanged,
            ApiDifference.ConversionKindChanged => ConversionKindChanged,
            ApiDifference.AccessorKindChanged => InitOrRequiredChanged,
            ApiDifference.MemberModifierChanged memberModifierChanged => GetRuleOf(memberModifierChanged),
            ApiDifference.VirtualityChanged virtualityChanged => GetRuleOf(virtualityChanged),
            ApiDifference.ConstChanged => ConstChanged,
            ApiDifference.ConstantValueChanged => ConstantValueChanged,
            ApiDifference.FieldReadOnlyChanged { IsAdded: false, IsMutableValueType: false } => RefReadOnlyLoosened,
            ApiDifference.FieldReadOnlyChanged => FieldReadOnlyChanged,
            ApiDifference.MemberTypeChanged { IsCovariantOverride: true } => OverrideReturnsMoreDerivedType,
            ApiDifference.MemberTypeChanged => MemberTypeChanged,
            ApiDifference.ReturnRefKindChanged { OldRefKind: RefKind.RefReadOnly, NewRefKind: RefKind.Ref, CanBeOverridden: false } => RefReadOnlyLoosened,
            ApiDifference.ReturnRefKindChanged => RefReturnChanged,
            ApiDifference.ParametersChanged => ParametersChanged,
            ApiDifference.ParameterRefKindChanged { Before.RefKind: RefKind.Ref, After.RefKind: RefKind.RefReadOnlyParameter, CanBeOverridden: false } => SignatureLoosened,
            ApiDifference.ParameterRefKindChanged => ParameterRefKindChanged,
            ApiDifference.ParameterRenamed => ParameterRenamed,
            ApiDifference.ParameterDefaultValueChanged { Change: DefaultValueChange.Added } => SignatureLoosened,
            ApiDifference.ParameterDefaultValueChanged => ParameterDefaultValueChanged,
            ApiDifference.ParamsChanged { IsAdded: true } => SignatureLoosened,
            ApiDifference.ParamsChanged => ParamsRemoved,
            ApiDifference.ParameterScopeChanged { Before.ScopedKind: ScopedKind.None } => SignatureLoosened,
            ApiDifference.ParameterScopeChanged => ParameterRefKindChanged,
            ApiDifference.ExtensionChanged { IsExtension: true } => SignatureLoosened,
            ApiDifference.ExtensionChanged => ExtensionThisRemoved,
            ApiDifference.TupleNamesChanged => TupleElementNamesChanged,
            ApiDifference.TypeParametersChanged => TypeParametersChanged,
            ApiDifference.ConstraintsChanged { IsTightened: true } => ConstraintTightened,
            ApiDifference.ConstraintsChanged { BreaksOverrides: true } => ConstraintTightened,
            ApiDifference.ConstraintsChanged => ConstraintLoosened,
            ApiDifference.VarianceChanged { Before.Variance: VarianceKind.None } => ConstraintLoosened,
            ApiDifference.VarianceChanged => VarianceRemoved,
            ApiDifference.NullabilityChanged { Change: NullabilityChange.Tightened } => NullabilityTightened,
            ApiDifference.NullabilityChanged => NullabilityLoosened,
            ApiDifference.AttributeAdded attributeAdded => GetRuleOfAddedAttribute(attributeAdded.Kind),
            ApiDifference.AttributeRemoved attributeRemoved => GetRuleOfRemovedAttribute(attributeRemoved.Kind),
            ApiDifference.AttributeChanged attributeChanged => GetRuleOfChangedAttribute(attributeChanged.OldKind, attributeChanged.NewKind),
            ApiDifference.PlatformSupportChanged { IsNarrowed: true } => ConsumerWarningAdded,
            ApiDifference.PlatformSupportChanged => EnablingAttributeAdded,
            ApiDifference.AttributeUsageChanged { Change: AttributeUsageChange.Narrowed } => CompileTimeAttributeRemoved,
            ApiDifference.AttributeUsageChanged { Change: AttributeUsageChange.Widened } => EnablingAttributeAdded,
            ApiDifference.AttributeUsageChanged => OtherAttributeChanged,
            ApiDifference.MethodImplementationChanged => ToolingAttributeChanged,
        };
    }

    private static VersioningRule GetRuleOf(ApiDifference.TypeModifierChanged difference)
    {
        return (difference.Modifier, difference.IsAdded) switch
        {
            (ApiModifier.Closed, _) => ExhaustiveCasesChanged,
            (ApiModifier.ReadOnly, true) => ReadOnlyAdded,
            (ApiModifier.ReadOnly, false) => StructReadOnlyRemoved,
            (ApiModifier.Static, true) => ClassClosedToConsumers,
            (ApiModifier.Sealed or ApiModifier.Abstract, true) => difference.AffectsConsumers ? ClassClosedToConsumers : ModifierWithoutEffectChanged,
            _ => InheritanceOpened,
        };
    }

    private static VersioningRule GetRuleOf(ApiDifference.MemberModifierChanged difference)
    {
        return (difference.Modifier, difference.IsAdded) switch
        {
            (ApiModifier.ReadOnly, true) => ReadOnlyAdded,
            (ApiModifier.ReadOnly, false) => StructReadOnlyRemoved,
            (ApiModifier.Required, true) => InitOrRequiredChanged,
            (ApiModifier.Required, false) => SignatureLoosened,
            _ => StaticChanged,
        };
    }

    private static VersioningRule GetRuleOf(ApiDifference.VirtualityChanged difference)
    {
        var isInterfaceMember = difference.After.ContainingType?.TypeKind == TypeKind.Interface;
        return (difference.OldVirtuality, difference.NewVirtuality) switch
        {
            (_, ApiVirtuality.Abstract) => isInterfaceMember ? InterfaceMemberWithoutImplementationAdded : MemberMadeAbstract,
            (ApiVirtuality.None, _) => VirtualAdded,
            (ApiVirtuality.Abstract, ApiVirtuality.Virtual or ApiVirtuality.Override) => InheritanceOpened,
            (ApiVirtuality.SealedOverride, _) => InheritanceOpened,
            _ => isInterfaceMember ? InterfaceMemberWithoutImplementationAdded : VirtualRemoved,
        };
    }

    private static VersioningRule GetRuleOfAddedAttribute(ApiAttributeKind kind)
    {
        return kind switch
        {
            ApiAttributeKind.Flags => FlagsChanged,
            ApiAttributeKind.ObsoleteWarning => ObsoleteWarningAdded,
            ApiAttributeKind.ObsoleteError or ApiAttributeKind.Experimental => ObsoleteErrorOrExperimentalAdded,
            ApiAttributeKind.RequiresCapability => ConsumerWarningAdded,
            ApiAttributeKind.CompileTime => EnablingAttributeAdded,
            ApiAttributeKind.InlineArray => LayoutChanged,
            ApiAttributeKind.OverloadResolutionPriority => OverloadResolutionPriorityChanged,
            ApiAttributeKind.Tooling => ToolingAttributeChanged,
            _ => OtherAttributeChanged,
        };
    }

    private static VersioningRule GetRuleOfRemovedAttribute(ApiAttributeKind kind)
    {
        return kind switch
        {
            ApiAttributeKind.Flags => FlagsChanged,
            ApiAttributeKind.Experimental => ExperimentalApiChanged,
            ApiAttributeKind.CompileTime => CompileTimeAttributeRemoved,
            ApiAttributeKind.Serialization => SerializationAttributeChanged,
            ApiAttributeKind.InlineArray => LayoutChanged,
            ApiAttributeKind.OverloadResolutionPriority => OverloadResolutionPriorityChanged,
            ApiAttributeKind.Tooling => ToolingAttributeChanged,
            _ => OtherAttributeChanged,
        };
    }

    private static VersioningRule GetRuleOfChangedAttribute(ApiAttributeKind oldKind, ApiAttributeKind newKind)
    {
        return (oldKind, newKind) switch
        {
            (ApiAttributeKind.ObsoleteWarning, ApiAttributeKind.ObsoleteError) => ObsoleteErrorOrExperimentalAdded,
            (_, ApiAttributeKind.Experimental) => ObsoleteErrorOrExperimentalAdded,
            (_, ApiAttributeKind.CompileTime) => CompileTimeAttributeRemoved,
            (_, ApiAttributeKind.Serialization) => SerializationAttributeChanged,
            (_, ApiAttributeKind.InlineArray) => LayoutChanged,
            (_, ApiAttributeKind.OverloadResolutionPriority) => OverloadResolutionPriorityChanged,
            (_, ApiAttributeKind.Tooling) => ToolingAttributeChanged,
            _ => OtherAttributeChanged,
        };
    }
}
