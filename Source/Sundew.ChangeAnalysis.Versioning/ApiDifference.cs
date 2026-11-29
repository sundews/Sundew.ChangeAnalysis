// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiDifference.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using Microsoft.CodeAnalysis;

/// <summary>
/// A difference between the public API of two versions of an assembly: the version that consumers have, which is the base, and the version that is compared to it.
/// A difference says what changed and nothing about what that means for a version: <see cref="VersioningRules.GetRule(ApiDifference)"/> gives the rule that it falls under.
/// </summary>
/// <param name="Symbol">The symbol that the difference is about: as it is after the change, and as it was when the change removed it.</param>
/// <param name="Message">The message that describes the difference.</param>
public closed partial record ApiDifference(ISymbol Symbol, string Message)
{
    /// <summary>
    /// Gets a value indicating whether the difference is in API that the base marked as experimental. Its consumers have accepted that it changes.
    /// </summary>
    public bool IsExperimental { get; init; }

    /// <summary>
    /// The assembly has another name.
    /// </summary>
    /// <param name="Before">The assembly of the base.</param>
    /// <param name="After">The assembly.</param>
    public sealed partial record AssemblyRenamed(IAssemblySymbol Before, IAssemblySymbol After)
        : ApiDifference(After, $"The assembly '{Before.Name}' was renamed to '{After.Name}'.");

    /// <summary>
    /// The key that the assembly is signed with was changed, added or removed.
    /// </summary>
    /// <param name="Before">The assembly of the base.</param>
    /// <param name="After">The assembly.</param>
    public sealed partial record StrongNameChanged(IAssemblySymbol Before, IAssemblySymbol After)
        : ApiDifference(After, $"The strong name key of the assembly '{After.Name}' changed.");

    /// <summary>
    /// A type is no longer there: it was removed, renamed or moved to another namespace, and the assembly does not forward it.
    /// </summary>
    /// <param name="Type">The type of the base.</param>
    public sealed partial record TypeRemoved(INamedTypeSymbol Type)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} was removed.");

    /// <summary>
    /// A type was added, or the assembly forwards it now.
    /// </summary>
    /// <param name="Type">The type.</param>
    public sealed partial record TypeAdded(INamedTypeSymbol Type)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} was added.");

    /// <summary>
    /// A type, a member or an accessor can be used by less code outside of the assembly than before.
    /// </summary>
    /// <param name="Before">The symbol of the base.</param>
    /// <param name="After">The symbol.</param>
    /// <param name="OldVisibility">How far the symbol was visible.</param>
    /// <param name="NewVisibility">How far the symbol is visible.</param>
    public sealed partial record VisibilityReduced(ISymbol Before, ISymbol After, ApiVisibility OldVisibility, ApiVisibility NewVisibility)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} was {ApiNames.GetAccessibility(Before)} and is {ApiNames.GetAccessibility(After)}.");

    /// <summary>
    /// A type, a member or an accessor can be used by more code outside of the assembly than before.
    /// </summary>
    /// <param name="Before">The symbol of the base.</param>
    /// <param name="After">The symbol.</param>
    /// <param name="BreaksOverrides">Whether types outside of the assembly could override the member, in which case their overrides no longer compile.</param>
    public sealed partial record VisibilityExpanded(ISymbol Before, ISymbol After, bool BreaksOverrides)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} was {ApiNames.GetAccessibility(Before)} and is {ApiNames.GetAccessibility(After)}.");

    /// <summary>
    /// A type is of another kind, such as a class that became a struct or a record.
    /// </summary>
    /// <param name="Before">The type of the base.</param>
    /// <param name="After">The type.</param>
    /// <param name="OldKind">The kind the type was of.</param>
    /// <param name="NewKind">The kind the type is of.</param>
    public sealed partial record TypeKindChanged(INamedTypeSymbol Before, INamedTypeSymbol After, ApiTypeKind OldKind, ApiTypeKind NewKind)
        : ApiDifference(After, $"The type '{ApiNames.Display(After)}' was a {ApiNames.GetKind(OldKind)} and is a {ApiNames.GetKind(NewKind)}.");

    /// <summary>
    /// A modifier was added to or removed from a type.
    /// </summary>
    /// <param name="Before">The type of the base.</param>
    /// <param name="After">The type.</param>
    /// <param name="Modifier">The modifier.</param>
    /// <param name="IsAdded">Whether the modifier was added, and not removed.</param>
    /// <param name="AffectsConsumers">Whether code outside of the assembly could do what the modifier forbids:
    /// derive from a class that is sealed now, or create a class that is abstract now. It is true for the other modifiers.</param>
    public sealed partial record TypeModifierChanged(INamedTypeSymbol Before, INamedTypeSymbol After, ApiModifier Modifier, bool IsAdded, bool AffectsConsumers)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsAdded ? "is now" : "is no longer")} {ApiNames.GetModifier(Modifier)}.");

    /// <summary>
    /// A class no longer has a class among the classes that it derives from.
    /// </summary>
    /// <param name="Type">The type.</param>
    /// <param name="BaseType">The class that it derived from.</param>
    public sealed partial record BaseTypeRemoved(INamedTypeSymbol Type, INamedTypeSymbol BaseType)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} no longer derives from '{ApiNames.Display(BaseType)}'.");

    /// <summary>
    /// A class has a new class among the classes that it derives from.
    /// </summary>
    /// <param name="Type">The type.</param>
    /// <param name="BaseType">The class that it derives from now.</param>
    public sealed partial record BaseTypeAdded(INamedTypeSymbol Type, INamedTypeSymbol BaseType)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} now derives from '{ApiNames.Display(BaseType)}'.");

    /// <summary>
    /// A type no longer has an interface, neither itself nor through a base type or another interface.
    /// </summary>
    /// <param name="Type">The type.</param>
    /// <param name="Interface">The interface that it had.</param>
    public sealed partial record InterfaceRemoved(INamedTypeSymbol Type, INamedTypeSymbol Interface)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} no longer implements '{ApiNames.Display(Interface)}'.");

    /// <summary>
    /// A type has a new interface. For an interface that is a new base interface.
    /// </summary>
    /// <param name="Type">The type.</param>
    /// <param name="Interface">The interface that it has now.</param>
    public sealed partial record InterfaceAdded(INamedTypeSymbol Type, INamedTypeSymbol Interface)
        : ApiDifference(Type, $"The {ApiNames.Describe(Type)} now implements '{ApiNames.Display(Interface)}'.");

    /// <summary>
    /// The underlying type of an enum changed.
    /// </summary>
    /// <param name="Before">The enum of the base.</param>
    /// <param name="After">The enum.</param>
    public sealed partial record EnumUnderlyingTypeChanged(INamedTypeSymbol Before, INamedTypeSymbol After)
        : ApiDifference(After, $"The underlying type of the enum '{ApiNames.Display(After)}' changed from '{Before.EnumUnderlyingType?.ToDisplayString()}' to '{After.EnumUnderlyingType?.ToDisplayString()}'.");

    /// <summary>
    /// The fields of a struct changed in a way that breaks code that uses the struct.
    /// </summary>
    /// <param name="Before">The struct of the base.</param>
    /// <param name="After">The struct.</param>
    /// <param name="Change">What changed.</param>
    public sealed partial record StructFieldsChanged(INamedTypeSymbol Before, INamedTypeSymbol After, StructFieldsChange Change)
        : ApiDifference(After, Change == StructFieldsChange.FirstNonPublicField ? $"The struct '{ApiNames.Display(After)}' got its first field that is not public." : $"The struct '{ApiNames.Display(After)}' is no longer an unmanaged type.");

    /// <summary>
    /// A case was added to an exhaustive set of cases.
    /// </summary>
    /// <param name="Type">The type whose cases are exhaustive.</param>
    /// <param name="Case">The case that was added: a type or an enum member.</param>
    /// <param name="Kind">What makes the cases exhaustive.</param>
    public sealed partial record CaseAdded(INamedTypeSymbol Type, ISymbol Case, ApiCaseKind Kind)
        : ApiDifference(Type, $"The case '{ApiNames.Display(Case)}' was added to the {ApiNames.Describe(Type)}.");

    /// <summary>
    /// A case was removed from an exhaustive set of cases.
    /// </summary>
    /// <param name="Type">The type whose cases are exhaustive.</param>
    /// <param name="Case">The case that was removed.</param>
    /// <param name="Kind">What makes the cases exhaustive.</param>
    public sealed partial record CaseRemoved(INamedTypeSymbol Type, ISymbol Case, ApiCaseKind Kind)
        : ApiDifference(Type, $"The case '{ApiNames.Display(Case)}' was removed from the {ApiNames.Describe(Type)}.");

    /// <summary>
    /// The layout of a struct changed: its kind, packing or size, or the offset of a field.
    /// </summary>
    /// <param name="Before">The struct or the field of the base.</param>
    /// <param name="After">The struct or the field.</param>
    /// <param name="OldLayout">The layout it had.</param>
    /// <param name="NewLayout">The layout it has.</param>
    public sealed partial record LayoutChanged(ISymbol Before, ISymbol After, string OldLayout, string NewLayout)
        : ApiDifference(After, $"The layout of the {ApiNames.Describe(After)} changed from {OldLayout} to {NewLayout}.");

    /// <summary>
    /// A type became serializable or is no longer serializable.
    /// </summary>
    /// <param name="Before">The type of the base.</param>
    /// <param name="After">The type.</param>
    /// <param name="IsAdded">Whether the type became serializable.</param>
    public sealed partial record SerializableChanged(INamedTypeSymbol Before, INamedTypeSymbol After, bool IsAdded)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsAdded ? "is now" : "is no longer")} serializable.");

    /// <summary>
    /// A member or an accessor is no longer there: it was removed or renamed, and no base class has it.
    /// </summary>
    /// <param name="Member">The member of the base.</param>
    public sealed partial record MemberRemoved(ISymbol Member)
        : ApiDifference(Member, $"The {ApiNames.Describe(Member)} was removed.");

    /// <summary>
    /// A member or an accessor was added.
    /// </summary>
    /// <param name="Member">The member.</param>
    /// <param name="MustBeImplemented">Whether types outside of the assembly that implement the interface or derive from the class have to implement the member.</param>
    /// <param name="MustBeSet">Whether the member is a required property or field of a type that code outside of the assembly creates, which has to set it from now on.</param>
    public sealed partial record MemberAdded(ISymbol Member, bool MustBeImplemented, bool MustBeSet = false)
        : ApiDifference(Member, $"The {ApiNames.Describe(Member)} was added.{(MustBeImplemented ? " Types outside of the assembly have to implement it." : string.Empty)}{(MustBeSet ? " Code that creates the type has to set it." : string.Empty)}");

    /// <summary>
    /// An override was added or removed, while the member that it overrides is there before and after.
    /// </summary>
    /// <param name="Member">The override: as it is when it was added, and as it was when it was removed.</param>
    /// <param name="IsAdded">Whether the override was added.</param>
    public sealed partial record OverrideChanged(ISymbol Member, bool IsAdded)
        : ApiDifference(Member, $"The {ApiNames.Describe(Member)}, which is an override, was {(IsAdded ? "added" : "removed")}. The member it overrides is there as before.");

    /// <summary>
    /// A field became a property, or a property a field.
    /// </summary>
    /// <param name="Before">The member of the base.</param>
    /// <param name="After">The member.</param>
    public sealed partial record MemberKindChanged(ISymbol Before, ISymbol After)
        : ApiDifference(After, $"The {ApiNames.Describe(Before)} is now a {ApiNames.GetKind(After)}.");

    /// <summary>
    /// A conversion changed between implicit and explicit.
    /// </summary>
    /// <param name="Before">The conversion of the base.</param>
    /// <param name="After">The conversion.</param>
    public sealed partial record ConversionKindChanged(IMethodSymbol Before, IMethodSymbol After)
        : ApiDifference(After, $"The {ApiNames.Describe(Before)} is now '{ApiNames.Display(After)}'.");

    /// <summary>
    /// The accessor that sets a property changed between set and init.
    /// </summary>
    /// <param name="Before">The property of the base.</param>
    /// <param name="After">The property.</param>
    /// <param name="IsInit">Whether the accessor is an init accessor now.</param>
    public sealed partial record AccessorKindChanged(IPropertySymbol Before, IPropertySymbol After, bool IsInit)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} is now set with {(IsInit ? "an init accessor" : "a set accessor")}.");

    /// <summary>
    /// A modifier was added to or removed from a member.
    /// </summary>
    /// <param name="Before">The member of the base.</param>
    /// <param name="After">The member.</param>
    /// <param name="Modifier">The modifier.</param>
    /// <param name="IsAdded">Whether the modifier was added, and not removed.</param>
    public sealed partial record MemberModifierChanged(ISymbol Before, ISymbol After, ApiModifier Modifier, bool IsAdded)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsAdded ? "is now" : "is no longer")} {ApiNames.GetModifier(Modifier)}.");

    /// <summary>
    /// Whether or how a member can be overridden changed, for a member of a type that code outside of the assembly can derive from or implement.
    /// </summary>
    /// <param name="Before">The member of the base. For an override that was added it is the member that the override overrides.</param>
    /// <param name="After">The member.</param>
    /// <param name="OldVirtuality">How the member took part in overriding.</param>
    /// <param name="NewVirtuality">How the member takes part in overriding.</param>
    public sealed partial record VirtualityChanged(ISymbol Before, ISymbol After, ApiVirtuality OldVirtuality, ApiVirtuality NewVirtuality)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} was {ApiNames.GetVirtuality(OldVirtuality)} and is {ApiNames.GetVirtuality(NewVirtuality)}.");

    /// <summary>
    /// A constant became a field that is not a constant, or the reverse.
    /// </summary>
    /// <param name="Before">The field of the base.</param>
    /// <param name="After">The field.</param>
    /// <param name="IsConst">Whether the field is a constant now.</param>
    public sealed partial record ConstChanged(IFieldSymbol Before, IFieldSymbol After, bool IsConst)
        : ApiDifference(After, $"The {ApiNames.Describe(Before)} {(IsConst ? "is now" : "is no longer")} a constant.");

    /// <summary>
    /// The value of a constant or of an enum member changed.
    /// </summary>
    /// <param name="Before">The field of the base.</param>
    /// <param name="After">The field.</param>
    /// <param name="OldValue">The value it had.</param>
    /// <param name="NewValue">The value it has.</param>
    public sealed partial record ConstantValueChanged(IFieldSymbol Before, IFieldSymbol After, string OldValue, string NewValue)
        : ApiDifference(After, $"The value of the {ApiNames.Describe(After)} changed from {OldValue} to {NewValue}.");

    /// <summary>
    /// The readonly modifier was added to or removed from a field.
    /// </summary>
    /// <param name="Before">The field of the base.</param>
    /// <param name="After">The field.</param>
    /// <param name="IsAdded">Whether the modifier was added, and not removed.</param>
    /// <param name="IsMutableValueType">Whether the type of the field is a value type that can be changed, so that removing the modifier changes what code that calls its members does.</param>
    public sealed partial record FieldReadOnlyChanged(IFieldSymbol Before, IFieldSymbol After, bool IsAdded, bool IsMutableValueType)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsAdded ? "is now" : "is no longer")} readonly.");

    /// <summary>
    /// The type of a field, property or event changed, or the type that a method, an indexer or a delegate returns. That includes a change between returning a value and returning a reference.
    /// </summary>
    /// <param name="Before">The member of the base. For an override that was added it is the member that the override overrides.</param>
    /// <param name="After">The member.</param>
    /// <param name="IsCovariantOverride">Whether the member is an override that returns a type that derives from the one it returned before.</param>
    public sealed partial record MemberTypeChanged(ISymbol Before, ISymbol After, bool IsCovariantOverride)
        : ApiDifference(After, $"The type of the {ApiNames.Describe(After)} changed from '{ApiNames.DisplayType(Before)}' to '{ApiNames.DisplayType(After)}'.");

    /// <summary>
    /// A member that returns a reference changed between ref and ref readonly.
    /// </summary>
    /// <param name="Before">The member of the base.</param>
    /// <param name="After">The member.</param>
    /// <param name="OldRefKind">How the member returned.</param>
    /// <param name="NewRefKind">How the member returns.</param>
    /// <param name="CanBeOverridden">Whether types outside of the assembly could override or implement the member.</param>
    public sealed partial record ReturnRefKindChanged(ISymbol Before, ISymbol After, RefKind OldRefKind, RefKind NewRefKind, bool CanBeOverridden)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} returned {ApiNames.GetReturnRefKind(OldRefKind)} and returns {ApiNames.GetReturnRefKind(NewRefKind)}.");

    /// <summary>
    /// The parameters of a member changed: one was added or removed, they are in another order, or one is of another type.
    /// </summary>
    /// <param name="Before">The member of the base.</param>
    /// <param name="After">The member.</param>
    public sealed partial record ParametersChanged(ISymbol Before, ISymbol After)
        : ApiDifference(After, $"The parameters of the {ApiNames.Describe(Before)} changed: it is now '{ApiNames.Display(After)}'.");

    /// <summary>
    /// The way a parameter is passed changed: by value, by ref, as out, as in or by ref readonly.
    /// </summary>
    /// <param name="Before">The parameter of the base.</param>
    /// <param name="After">The parameter.</param>
    /// <param name="CanBeOverridden">Whether types outside of the assembly could override or implement the member of the parameter.</param>
    public sealed partial record ParameterRefKindChanged(IParameterSymbol Before, IParameterSymbol After, bool CanBeOverridden)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} was passed {ApiNames.GetRefKind(Before.RefKind)} and is passed {ApiNames.GetRefKind(After.RefKind)}.");

    /// <summary>
    /// A parameter has another name.
    /// </summary>
    /// <param name="Before">The parameter of the base.</param>
    /// <param name="After">The parameter.</param>
    public sealed partial record ParameterRenamed(IParameterSymbol Before, IParameterSymbol After)
        : ApiDifference(After, $"The parameter '{Before.Name}' of the {ApiNames.Describe(After.ContainingSymbol)} was renamed to '{After.Name}'.");

    /// <summary>
    /// The default value of a parameter was added, removed or changed.
    /// </summary>
    /// <param name="Before">The parameter of the base.</param>
    /// <param name="After">The parameter.</param>
    /// <param name="Change">What changed.</param>
    public sealed partial record ParameterDefaultValueChanged(IParameterSymbol Before, IParameterSymbol After, DefaultValueChange Change)
        : ApiDifference(After, Change switch
        {
            DefaultValueChange.Added => $"The {ApiNames.Describe(After)} got a default value.",
            DefaultValueChange.Removed => $"The {ApiNames.Describe(After)} lost its default value.",
            _ => $"The default value of the {ApiNames.Describe(After)} changed.",
        });

    /// <summary>
    /// The params modifier was added to or removed from a parameter.
    /// </summary>
    /// <param name="Before">The parameter of the base.</param>
    /// <param name="After">The parameter.</param>
    /// <param name="IsAdded">Whether the modifier was added, and not removed.</param>
    public sealed partial record ParamsChanged(IParameterSymbol Before, IParameterSymbol After, bool IsAdded)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsAdded ? "is now" : "is no longer")} a params parameter.");

    /// <summary>
    /// The scoped modifier was added to or removed from a parameter.
    /// </summary>
    /// <param name="Before">The parameter of the base.</param>
    /// <param name="After">The parameter.</param>
    public sealed partial record ParameterScopeChanged(IParameterSymbol Before, IParameterSymbol After)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} was {ApiNames.GetScope(Before.ScopedKind)} and is {ApiNames.GetScope(After.ScopedKind)}.");

    /// <summary>
    /// A static method became an extension method, or is no longer one.
    /// </summary>
    /// <param name="Before">The method of the base.</param>
    /// <param name="After">The method.</param>
    /// <param name="IsExtension">Whether the method is an extension method now.</param>
    public sealed partial record ExtensionChanged(IMethodSymbol Before, IMethodSymbol After, bool IsExtension)
        : ApiDifference(After, $"The {ApiNames.Describe(After)} {(IsExtension ? "is now" : "is no longer")} an extension method.");

    /// <summary>
    /// The names of the elements of a tuple in the type of a member or parameter changed.
    /// </summary>
    /// <param name="Before">The member or parameter of the base.</param>
    /// <param name="After">The member or parameter.</param>
    public sealed partial record TupleNamesChanged(ISymbol Before, ISymbol After)
        : ApiDifference(After, $"The names of the tuple elements of the {ApiNames.Describe(After)} changed.");

    /// <summary>
    /// The type parameters of a type or method changed: one was added or removed, or they are in another order.
    /// </summary>
    /// <param name="Before">The type or method of the base.</param>
    /// <param name="After">The type or method.</param>
    public sealed partial record TypeParametersChanged(ISymbol Before, ISymbol After)
        : ApiDifference(After, $"The type parameters of the {ApiNames.Describe(Before)} changed: it is now '{ApiNames.Display(After)}'.");

    /// <summary>
    /// The constraints of a type parameter changed.
    /// </summary>
    /// <param name="Before">The type parameter of the base.</param>
    /// <param name="After">The type parameter.</param>
    /// <param name="IsTightened">Whether a type argument that was allowed may no longer be allowed.</param>
    /// <param name="BreaksOverrides">Whether the type parameter is the one of a method that types outside of the assembly could override or implement.
    /// Their methods have the constraints of the base, and a method cannot override or implement one whose constraints are weaker than its own.</param>
    public sealed partial record ConstraintsChanged(ITypeParameterSymbol Before, ITypeParameterSymbol After, bool IsTightened, bool BreaksOverrides)
        : ApiDifference(After, $"The constraints of the {ApiNames.Describe(After)} were {(IsTightened ? "tightened" : "loosened")}.");

    /// <summary>
    /// The variance of a type parameter of an interface or delegate changed.
    /// </summary>
    /// <param name="Before">The type parameter of the base.</param>
    /// <param name="After">The type parameter.</param>
    public sealed partial record VarianceChanged(ITypeParameterSymbol Before, ITypeParameterSymbol After)
        : ApiDifference(After, $"The variance of the {ApiNames.Describe(After)} changed from {ApiNames.GetVariance(Before.Variance)} to {ApiNames.GetVariance(After.Variance)}.");

    /// <summary>
    /// The nullable annotations of a member, a parameter or a type parameter changed, or the attributes that say when a value is null.
    /// </summary>
    /// <param name="Before">The symbol of the base.</param>
    /// <param name="After">The symbol.</param>
    /// <param name="Change">What changed.</param>
    public sealed partial record NullabilityChanged(ISymbol Before, ISymbol After, NullabilityChange Change)
        : ApiDifference(After, Change switch
        {
            NullabilityChange.Tightened => $"The nullability of the {ApiNames.Describe(After)} was tightened.",
            NullabilityChange.Loosened => $"The nullability of the {ApiNames.Describe(After)} was loosened.",
            _ => $"The {ApiNames.Describe(After)} got nullable annotations.",
        });

    /// <summary>
    /// An attribute was added to a type, a member, a parameter or the value that a method returns.
    /// </summary>
    /// <param name="Target">The symbol that the attribute is on.</param>
    /// <param name="Attribute">The attribute.</param>
    /// <param name="Kind">The kind of the attribute.</param>
    /// <param name="IsOnReturnValue">Whether the attribute is on the value that the symbol returns.</param>
    public sealed partial record AttributeAdded(ISymbol Target, AttributeData Attribute, ApiAttributeKind Kind, bool IsOnReturnValue)
        : ApiDifference(Target, $"The attribute '{ApiNames.DisplayAttribute(Attribute)}' was added to the {ApiNames.DescribeTarget(Target, IsOnReturnValue)}.");

    /// <summary>
    /// An attribute was removed from a type, a member, a parameter or the value that a method returns.
    /// </summary>
    /// <param name="Target">The symbol that the attribute was on.</param>
    /// <param name="Attribute">The attribute.</param>
    /// <param name="Kind">The kind of the attribute.</param>
    /// <param name="IsOnReturnValue">Whether the attribute was on the value that the symbol returns.</param>
    public sealed partial record AttributeRemoved(ISymbol Target, AttributeData Attribute, ApiAttributeKind Kind, bool IsOnReturnValue)
        : ApiDifference(Target, $"The attribute '{ApiNames.DisplayAttribute(Attribute)}' was removed from the {ApiNames.DescribeTarget(Target, IsOnReturnValue)}.");

    /// <summary>
    /// The arguments of an attribute changed.
    /// </summary>
    /// <param name="Target">The symbol that the attribute is on.</param>
    /// <param name="Before">The attribute of the base.</param>
    /// <param name="After">The attribute.</param>
    /// <param name="OldKind">The kind the attribute was of.</param>
    /// <param name="NewKind">The kind the attribute is of.</param>
    /// <param name="IsOnReturnValue">Whether the attribute is on the value that the symbol returns.</param>
    public sealed partial record AttributeChanged(ISymbol Target, AttributeData Before, AttributeData After, ApiAttributeKind OldKind, ApiAttributeKind NewKind, bool IsOnReturnValue)
        : ApiDifference(Target, $"The arguments of the attribute '{ApiNames.DisplayAttribute(After)}' on the {ApiNames.DescribeTarget(Target, IsOnReturnValue)} changed.");

    /// <summary>
    /// The platforms that a type or member says it supports changed.
    /// </summary>
    /// <param name="Before">The symbol of the base.</param>
    /// <param name="After">The symbol.</param>
    /// <param name="IsNarrowed">Whether a platform that was supported is no longer supported.</param>
    public sealed partial record PlatformSupportChanged(ISymbol Before, ISymbol After, bool IsNarrowed)
        : ApiDifference(After, $"The platforms that the {ApiNames.Describe(After)} supports were {(IsNarrowed ? "narrowed" : "widened")}.");

    /// <summary>
    /// Where an attribute can be used changed.
    /// </summary>
    /// <param name="Before">The attribute class of the base.</param>
    /// <param name="After">The attribute class.</param>
    /// <param name="Change">What changed.</param>
    public sealed partial record AttributeUsageChanged(INamedTypeSymbol Before, INamedTypeSymbol After, AttributeUsageChange Change)
        : ApiDifference(After, Change switch
        {
            AttributeUsageChange.Narrowed => $"Where the attribute '{ApiNames.Display(After)}' can be used was narrowed.",
            AttributeUsageChange.Widened => $"Where the attribute '{ApiNames.Display(After)}' can be used was widened.",
            _ => $"Whether the attribute '{ApiNames.Display(After)}' is inherited changed.",
        });

    /// <summary>
    /// The flags that say how a method is implemented changed, such as the ones that ask for a method to be inlined or not.
    /// </summary>
    /// <param name="Before">The method of the base.</param>
    /// <param name="After">The method.</param>
    public sealed partial record MethodImplementationChanged(IMethodSymbol Before, IMethodSymbol After)
        : ApiDifference(After, $"The implementation flags of the {ApiNames.Describe(After)} changed from '{Before.MethodImplementationFlags}' to '{After.MethodImplementationFlags}'.");
}
