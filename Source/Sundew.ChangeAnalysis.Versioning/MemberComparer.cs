// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MemberComparer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

/// <summary>
/// Compares the members of a type of the public API to the members of the same type of the base.
/// </summary>
internal sealed class MemberComparer
{
    private const string ImplicitConversionName = "op_Implicit";
    private const string ExplicitConversionName = "op_Explicit";

    private readonly ComparisonContext context;
    private readonly INamedTypeSymbol baseType;
    private readonly INamedTypeSymbol type;
    private readonly bool baseCanBeDerived;
    private readonly bool canBeDerived;
    private readonly Dictionary<string, string> baseExtensionReceivers;
    private readonly Dictionary<string, string> extensionReceivers;

    public MemberComparer(ComparisonContext context, INamedTypeSymbol baseType, INamedTypeSymbol type)
    {
        this.context = context;
        this.baseType = baseType;
        this.type = type;
        this.baseExtensionReceivers = GetExtensionReceivers(baseType);
        this.extensionReceivers = GetExtensionReceivers(type);

        // Whether consumers may have derived from the type decides what a change of its members means for them.
        this.baseCanBeDerived = ApiSymbols.CanBeDerivedFromOutside(baseType);

        // Protected members are compared when either version can be derived from: that the type can no longer be derived from,
        // or can be from now on, is a difference of the type, which is not repeated for each of its protected members.
        this.canBeDerived = this.baseCanBeDerived || ApiSymbols.CanBeDerivedFromOutside(type);
    }

    public void Compare()
    {
        var baseMembers = ApiSymbols.GetMembers(this.baseType);
        var members = ApiSymbols.GetMembers(this.type);
        var removedMembers = new List<ISymbol>();
        var addedMembers = new List<ISymbol>();
        foreach (var id in baseMembers.Keys.Union(members.Keys).Order(StringComparer.Ordinal))
        {
            this.context.CancellationToken.ThrowIfCancellationRequested();
            baseMembers.TryGetValue(id, out var baseMember);
            members.TryGetValue(id, out var member);
            var baseVisibility = baseMember == null ? ApiVisibility.NotVisible : ApiSymbols.GetMemberVisibility(baseMember, this.canBeDerived);
            var visibility = member == null ? ApiVisibility.NotVisible : ApiSymbols.GetMemberVisibility(member, this.canBeDerived);
            if (baseVisibility != ApiVisibility.NotVisible)
            {
                if (member == null)
                {
                    removedMembers.Add(baseMember!);
                }
                else if (visibility == ApiVisibility.NotVisible)
                {
                    this.context.Add(ApiDifference._VisibilityReduced(baseMember!, member, baseVisibility, visibility), baseMember);
                }
                else
                {
                    this.Compare(baseMember!, member, baseVisibility, visibility);
                }
            }
            else if (visibility != ApiVisibility.NotVisible)
            {
                if (baseMember != null)
                {
                    this.context.Add(ApiDifference._VisibilityExpanded(baseMember, member!, false), baseMember);
                }
                else
                {
                    addedMembers.Add(member!);
                }
            }
            else if (baseMember == null && member is { IsAbstract: true } && this.baseCanBeDerived)
            {
                // An abstract member that classes outside of the assembly cannot override: they can no longer derive from the class.
                addedMembers.Add(member);
            }
        }

        this.PairFieldsAndProperties(removedMembers, addedMembers);
        this.PairConversions(removedMembers, addedMembers);
        this.PairSignatures(removedMembers, addedMembers);
        foreach (var removedMember in removedMembers)
        {
            this.AddRemoved(removedMember);
        }

        foreach (var addedMember in addedMembers)
        {
            this.AddAdded(addedMember);
        }
    }

    private static Dictionary<string, string> GetExtensionReceivers(INamedTypeSymbol type)
    {
        // The members of an extension block are part of the API as the static methods that implement them. What such a method does not tell
        // is what a static member extends, so that is looked up: the type that is extended, by the id of the method that implements the member.
        var receivers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!type.IsStatic)
        {
            return receivers;
        }

        foreach (var extension in type.GetTypeMembers())
        {
            if (!extension.IsExtension || extension.ExtensionParameter == null)
            {
                continue;
            }

            var receiver = ApiTypeNames.Get(extension.ExtensionParameter.Type);
            foreach (var member in extension.GetMembers())
            {
                var methods = member switch
                {
                    IMethodSymbol method => [method],
                    IPropertySymbol property => new[] { property.GetMethod, property.SetMethod },
                    _ => [],
                };
                foreach (var method in methods)
                {
                    var id = method?.AssociatedExtensionImplementation?.OriginalDefinition.GetDocumentationCommentId();
                    if (id != null)
                    {
                        receivers.TryAdd(id, receiver);
                    }
                }
            }
        }

        return receivers;
    }

    private static bool IsFieldOrProperty(ISymbol member)
    {
        return member is IFieldSymbol or IPropertySymbol { IsIndexer: false };
    }

    private static bool HasSignature(ISymbol member)
    {
        return member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.Constructor or MethodKind.UserDefinedOperator or MethodKind.DelegateInvoke } or IPropertySymbol { IsIndexer: true };
    }

    private static string GetSignatureGroup(ISymbol member)
    {
        return $"{member.Kind}:{(member as IMethodSymbol)?.MethodKind}:{member.Name}";
    }

    private static ImmutableArray<IParameterSymbol> GetParameters(ISymbol member)
    {
        return member switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => ImmutableArray<IParameterSymbol>.Empty,
        };
    }

    private static bool HaveSameParameterTypes(ISymbol baseMember, ISymbol member)
    {
        return GetParameters(baseMember).Select(x => ApiTypeNames.Get(x.Type)).SequenceEqual(GetParameters(member).Select(x => ApiTypeNames.Get(x.Type)), StringComparer.Ordinal);
    }

    private static string GetSignature(ISymbol member)
    {
        // The id of a member without the id of its type: the name and the parameters, which a member that moved to a base class keeps.
        var id = member.GetDocumentationCommentId() ?? string.Empty;
        var typeId = member.ContainingType?.GetDocumentationCommentId() ?? string.Empty;
        return id.Length > typeId.Length ? id[typeId.Length..] : id;
    }

    private static bool IsVirtualityChange(ApiVirtuality oldVirtuality, ApiVirtuality newVirtuality)
    {
        if (oldVirtuality == newVirtuality)
        {
            return false;
        }

        // What is left out changes nothing for a type that derives from the type: a virtual member that became an override or the reverse,
        // and a member that could not be overridden before and cannot be now.
        return (oldVirtuality, newVirtuality) switch
        {
            (_, ApiVirtuality.Abstract) => true,
            (ApiVirtuality.Abstract, _) => true,
            (ApiVirtuality.None, ApiVirtuality.Virtual or ApiVirtuality.Override) => true,
            (ApiVirtuality.SealedOverride, ApiVirtuality.Virtual or ApiVirtuality.Override) => true,
            (ApiVirtuality.Virtual or ApiVirtuality.Override, ApiVirtuality.None or ApiVirtuality.SealedOverride) => true,
            _ => false,
        };
    }

    private static bool IsMutableValueType(ITypeSymbol type)
    {
        // A type parameter can be given a struct that changes itself, unless it is known to be a class.
        return type.TypeKind == TypeKind.TypeParameter ? !type.IsReferenceType : type.IsValueType && !type.IsReadOnly && type.TypeKind != TypeKind.Enum;
    }

    private static bool DerivesFrom(ITypeSymbol type, string typeName)
    {
        return type is INamedTypeSymbol namedType
            && (ApiSymbols.GetBaseTypes(namedType).Any(x => ApiTypeNames.Get(x) == typeName) || namedType.AllInterfaces.Any(x => ApiTypeNames.Get(x) == typeName));
    }

    private static ITypeSymbol? GetReturnType(ISymbol member)
    {
        return member switch
        {
            IMethodSymbol method => method.ReturnType,
            IPropertySymbol property => property.Type,
            IEventSymbol @event => @event.Type,
            _ => null,
        };
    }

    private void Compare(ISymbol baseMember, ISymbol member, ApiVisibility baseVisibility, ApiVisibility visibility)
    {
        if (visibility < baseVisibility)
        {
            this.context.Add(ApiDifference._VisibilityReduced(baseMember, member, baseVisibility, visibility), baseMember);
        }
        else if (visibility > baseVisibility)
        {
            // A type outside of the assembly that overrides the member has to say the visibility of the member, so its override no longer compiles.
            this.context.Add(ApiDifference._VisibilityExpanded(baseMember, member, this.CanBeOverriddenOutside(baseMember)), baseMember);
        }

        if (baseMember.IsStatic != member.IsStatic)
        {
            this.context.Add(ApiDifference._MemberModifierChanged(baseMember, member, ApiModifier.Static, member.IsStatic), baseMember);
        }
        else if (this.baseCanBeDerived)
        {
            var oldVirtuality = ApiSymbols.GetVirtuality(baseMember);
            var newVirtuality = ApiSymbols.GetVirtuality(member);
            if (IsVirtualityChange(oldVirtuality, newVirtuality))
            {
                this.context.Add(ApiDifference._VirtualityChanged(baseMember, member, oldVirtuality, newVirtuality), baseMember);
            }
        }

        switch (baseMember, member)
        {
            case (IFieldSymbol baseField, IFieldSymbol field):
                this.CompareFields(baseField, field);
                break;
            case (IPropertySymbol baseProperty, IPropertySymbol property):
                this.CompareProperties(baseProperty, property, baseVisibility, visibility);
                break;
            case (IEventSymbol baseEvent, IEventSymbol @event):
                this.CompareEvents(baseEvent, @event);
                break;
            case (IMethodSymbol baseMethod, IMethodSymbol method):
                this.CompareMethods(baseMethod, method);
                break;
        }

        AttributeComparer.Compare(this.context, baseMember, member);
    }

    private void CompareFields(IFieldSymbol baseField, IFieldSymbol field)
    {
        var isTypeChanged = this.CompareType(baseField, field, baseField.Type, field.Type, baseField.RefKind != field.RefKind);
        if (baseField.IsConst != field.IsConst)
        {
            this.context.Add(ApiDifference._ConstChanged(baseField, field, field.IsConst), baseField);
        }
        else if (baseField.IsConst)
        {
            var oldValue = ApiNames.FormatConstant(baseField.ConstantValue);
            var newValue = ApiNames.FormatConstant(field.ConstantValue);
            if (oldValue != newValue)
            {
                this.context.Add(ApiDifference._ConstantValueChanged(baseField, field, oldValue, newValue), baseField);
            }
        }
        else if (baseField.IsReadOnly != field.IsReadOnly)
        {
            this.context.Add(ApiDifference._FieldReadOnlyChanged(baseField, field, field.IsReadOnly, IsMutableValueType(field.Type)), baseField);
        }

        if (baseField.IsRequired != field.IsRequired)
        {
            this.context.Add(ApiDifference._MemberModifierChanged(baseField, field, ApiModifier.Required, field.IsRequired), baseField);
        }

        if (!isTypeChanged)
        {
            // A field that cannot be assigned only gives its value.
            var position = field.IsConst || field.IsReadOnly ? NullabilityComparer.Position.Output : NullabilityComparer.Position.Both;
            this.CompareTypeDetails(baseField, field, baseField.Type, field.Type, baseField.NullableAnnotation, field.NullableAnnotation, position, baseField.GetAttributes(), field.GetAttributes());
        }
    }

    private void CompareProperties(IPropertySymbol baseProperty, IPropertySymbol property, ApiVisibility baseVisibility, ApiVisibility visibility)
    {
        var canBeOverridden = this.CanBeOverriddenOutside(baseProperty);
        var isTypeChanged = this.CompareType(baseProperty, property, baseProperty.Type, property.Type, (baseProperty.RefKind == RefKind.None) != (property.RefKind == RefKind.None));
        if (!isTypeChanged && baseProperty.RefKind != property.RefKind)
        {
            this.context.Add(ApiDifference._ReturnRefKindChanged(baseProperty, property, baseProperty.RefKind, property.RefKind, canBeOverridden), baseProperty);
        }

        var hasGetter = this.CompareAccessor(baseProperty.GetMethod, property.GetMethod, baseProperty, property, baseVisibility, visibility);
        var hasSetter = this.CompareAccessor(baseProperty.SetMethod, property.SetMethod, baseProperty, property, baseVisibility, visibility);
        if (hasSetter && baseProperty.SetMethod is { } baseSetter && property.SetMethod is { } setter && baseSetter.IsInitOnly != setter.IsInitOnly)
        {
            this.context.Add(ApiDifference._AccessorKindChanged(baseProperty, property, setter.IsInitOnly), baseProperty);
        }

        if (baseProperty.IsRequired != property.IsRequired)
        {
            this.context.Add(ApiDifference._MemberModifierChanged(baseProperty, property, ApiModifier.Required, property.IsRequired), baseProperty);
        }

        this.CompareReadOnly(baseProperty.GetMethod, property.GetMethod, baseProperty, property);
        SignatureComparer.CompareParameters(this.context, baseProperty.Parameters, property.Parameters, true, canBeOverridden);
        if (!isTypeChanged)
        {
            // A type outside of the assembly that overrides or implements the property says its type again, so either change of the annotation can give it a warning.
            var position = canBeOverridden || (hasGetter && hasSetter) ? NullabilityComparer.Position.Both : hasSetter ? NullabilityComparer.Position.Input : NullabilityComparer.Position.Output;
            this.CompareTypeDetails(baseProperty, property, baseProperty.Type, property.Type, baseProperty.NullableAnnotation, property.NullableAnnotation, position, baseProperty.GetAttributes(), property.GetAttributes());
        }
    }

    /// <summary>
    /// Compares an accessor of a property to the one of the base.
    /// </summary>
    /// <returns>Whether code outside of the assembly can use the accessor in either version.</returns>
    private bool CompareAccessor(IMethodSymbol? baseAccessor, IMethodSymbol? accessor, IPropertySymbol baseProperty, IPropertySymbol property, ApiVisibility basePropertyVisibility, ApiVisibility propertyVisibility)
    {
        var baseVisibility = baseAccessor == null ? ApiVisibility.NotVisible : ApiSymbols.GetMemberVisibility(baseAccessor, this.canBeDerived);
        var visibility = accessor == null ? ApiVisibility.NotVisible : ApiSymbols.GetMemberVisibility(accessor, this.canBeDerived);
        var isVisible = baseVisibility != ApiVisibility.NotVisible || visibility != ApiVisibility.NotVisible;

        // An accessor that is as visible as its property before and after has no difference of its own.
        if (baseVisibility == visibility || (baseVisibility == basePropertyVisibility && visibility == propertyVisibility))
        {
            return isVisible;
        }

        if (visibility == ApiVisibility.NotVisible)
        {
            this.context.Add(accessor == null ? ApiDifference._MemberRemoved(baseAccessor!) : ApiDifference._VisibilityReduced(baseAccessor!, accessor, baseVisibility, visibility), baseAccessor);
        }
        else if (baseVisibility == ApiVisibility.NotVisible)
        {
            // A type outside of the assembly that implements or overrides an abstract property has to add the accessor.
            this.context.Add(baseAccessor == null ? ApiDifference._MemberAdded(accessor!, baseProperty.IsAbstract && property.IsAbstract && this.baseCanBeDerived) : ApiDifference._VisibilityExpanded(baseAccessor, accessor!, false), baseAccessor);
        }
        else if (visibility < baseVisibility)
        {
            this.context.Add(ApiDifference._VisibilityReduced(baseAccessor!, accessor!, baseVisibility, visibility), baseAccessor);
        }
        else
        {
            this.context.Add(ApiDifference._VisibilityExpanded(baseAccessor!, accessor!, this.CanBeOverriddenOutside(baseProperty)), baseAccessor);
        }

        return isVisible;
    }

    private void CompareEvents(IEventSymbol baseEvent, IEventSymbol @event)
    {
        if (!this.CompareType(baseEvent, @event, baseEvent.Type, @event.Type, false))
        {
            this.CompareTypeDetails(baseEvent, @event, baseEvent.Type, @event.Type, baseEvent.NullableAnnotation, @event.NullableAnnotation, NullabilityComparer.Position.Both, baseEvent.GetAttributes(), @event.GetAttributes());
        }
    }

    private void CompareMethods(IMethodSymbol baseMethod, IMethodSymbol method)
    {
        var canBeOverridden = this.CanBeOverriddenOutside(baseMethod);
        var isTypeChanged = this.CompareType(baseMethod, method, baseMethod.ReturnType, method.ReturnType, (baseMethod.RefKind == RefKind.None) != (method.RefKind == RefKind.None));
        if (!isTypeChanged)
        {
            if (baseMethod.RefKind != method.RefKind)
            {
                this.context.Add(ApiDifference._ReturnRefKindChanged(baseMethod, method, baseMethod.RefKind, method.RefKind, canBeOverridden), baseMethod);
            }

            // What a method says about null is said by its return value and by the attributes of the method.
            // A type outside of the assembly that overrides or implements the method says the type again, so either change of the annotation can give it a warning.
            this.CompareTypeDetails(
                baseMethod,
                method,
                baseMethod.ReturnType,
                method.ReturnType,
                baseMethod.ReturnNullableAnnotation,
                method.ReturnNullableAnnotation,
                canBeOverridden ? NullabilityComparer.Position.Both : NullabilityComparer.Position.Output,
                baseMethod.GetReturnTypeAttributes().AddRange(baseMethod.GetAttributes()),
                method.GetReturnTypeAttributes().AddRange(method.GetAttributes()));
        }

        // The names of the parameters of an operator are not part of how it is used.
        SignatureComparer.CompareParameters(this.context, baseMethod.Parameters, method.Parameters, baseMethod.MethodKind is not (MethodKind.UserDefinedOperator or MethodKind.Conversion), canBeOverridden);
        SignatureComparer.CompareTypeParameters(this.context, baseMethod, method, baseMethod.TypeParameters, method.TypeParameters, canBeOverridden);
        if (baseMethod.IsExtensionMethod != method.IsExtensionMethod)
        {
            this.context.Add(ApiDifference._ExtensionChanged(baseMethod, method, method.IsExtensionMethod), baseMethod);
        }

        if (baseMethod.MethodImplementationFlags != method.MethodImplementationFlags)
        {
            this.context.Add(ApiDifference._MethodImplementationChanged(baseMethod, method), baseMethod);
        }

        this.CompareReadOnly(baseMethod, method, baseMethod, method);
        AttributeComparer.CompareReturnValue(this.context, baseMethod, method);
        if (this.baseExtensionReceivers.Count > 0
            && baseMethod.GetDocumentationCommentId() is { } id
            && this.baseExtensionReceivers.TryGetValue(id, out var baseReceiver)
            && this.extensionReceivers.TryGetValue(id, out var receiver)
            && baseReceiver != receiver)
        {
            // The member of an extension block extends another type, which is as if the first parameter of an extension method changed.
            this.context.Add(ApiDifference._ParametersChanged(baseMethod, method), baseMethod);
        }
    }

    private void CompareReadOnly(IMethodSymbol? baseMethod, IMethodSymbol? method, ISymbol baseMember, ISymbol member)
    {
        // Each member of a readonly struct is readonly, which is a difference of the struct and not of its members.
        if (baseMethod == null || method == null || baseMethod.IsStatic || method.IsStatic || this.baseType.TypeKind != TypeKind.Struct || this.baseType.IsReadOnly || this.type.IsReadOnly)
        {
            return;
        }

        if (baseMethod.IsReadOnly != method.IsReadOnly)
        {
            this.context.Add(ApiDifference._MemberModifierChanged(baseMember, member, ApiModifier.ReadOnly, method.IsReadOnly), baseMember);
        }
    }

    /// <summary>
    /// Compares the type of a member to the one of the base.
    /// </summary>
    /// <returns>Whether the type changed.</returns>
    private bool CompareType(ISymbol baseMember, ISymbol member, ITypeSymbol baseMemberType, ITypeSymbol memberType, bool isRefChanged)
    {
        var baseTypeName = ApiTypeNames.Get(baseMemberType);
        if (baseTypeName == ApiTypeNames.Get(memberType) && !isRefChanged)
        {
            return false;
        }

        this.context.Add(ApiDifference._MemberTypeChanged(baseMember, member, !isRefChanged && member.IsOverride && DerivesFrom(memberType, baseTypeName)), baseMember);
        return true;
    }

    private void CompareTypeDetails(
        ISymbol baseMember,
        ISymbol member,
        ITypeSymbol baseMemberType,
        ITypeSymbol memberType,
        NullableAnnotation baseAnnotation,
        NullableAnnotation annotation,
        NullabilityComparer.Position position,
        ImmutableArray<AttributeData> baseAttributes,
        ImmutableArray<AttributeData> attributes)
    {
        if (ApiTypeNames.Get(baseMemberType, ApiTypeNames.Parts.TupleNames) != ApiTypeNames.Get(memberType, ApiTypeNames.Parts.TupleNames))
        {
            this.context.Add(ApiDifference._TupleNamesChanged(baseMember, member), baseMember);
        }

        NullabilityComparer.Compare(this.context, baseMember, member, baseMemberType, memberType, baseAnnotation, annotation, position, baseAttributes, attributes);
    }

    private void PairFieldsAndProperties(List<ISymbol> removedMembers, List<ISymbol> addedMembers)
    {
        foreach (var removedMember in removedMembers.Where(IsFieldOrProperty).ToList())
        {
            var addedMember = addedMembers.FirstOrDefault(x => IsFieldOrProperty(x) && x.Kind != removedMember.Kind && x.Name == removedMember.Name && this.IsVisible(x));
            if (addedMember == null)
            {
                continue;
            }

            removedMembers.Remove(removedMember);
            addedMembers.Remove(addedMember);
            this.context.Add(ApiDifference._MemberKindChanged(removedMember, addedMember), removedMember);
        }
    }

    private void PairConversions(List<ISymbol> removedMembers, List<ISymbol> addedMembers)
    {
        // Whether a conversion is implicit is part of its name, so one that changed shows up as removed and added.
        foreach (var removedConversion in removedMembers.OfType<IMethodSymbol>().Where(x => x.Name is ImplicitConversionName or ExplicitConversionName).ToList())
        {
            var addedConversion = addedMembers.OfType<IMethodSymbol>().FirstOrDefault(x =>
                x.Name is ImplicitConversionName or ExplicitConversionName
                && x.Name != removedConversion.Name
                && HaveSameParameterTypes(removedConversion, x)
                && ApiTypeNames.Get(removedConversion.ReturnType) == ApiTypeNames.Get(x.ReturnType)
                && this.IsVisible(x));
            if (addedConversion == null)
            {
                continue;
            }

            removedMembers.Remove(removedConversion);
            addedMembers.Remove(addedConversion);
            this.context.Add(ApiDifference._ConversionKindChanged(removedConversion, addedConversion), removedConversion);
        }
    }

    private void PairSignatures(List<ISymbol> removedMembers, List<ISymbol> addedMembers)
    {
        // The parameters are part of the id of a member, so a member whose parameters changed shows up as removed and added.
        // When a type lost a single member of a name and gained a single one, they are taken to be the same member.
        foreach (var removedOfName in removedMembers.Where(HasSignature).ToLookup(GetSignatureGroup, StringComparer.Ordinal))
        {
            var addedOfName = addedMembers.Where(x => HasSignature(x) && GetSignatureGroup(x) == removedOfName.Key && this.IsVisible(x)).ToList();
            if (removedOfName.Count() != 1 || addedOfName.Count != 1)
            {
                continue;
            }

            var removedMember = removedOfName.First();
            var addedMember = addedOfName[0];
            removedMembers.Remove(removedMember);
            addedMembers.Remove(addedMember);
            if (removedMember is IMethodSymbol removedMethod && addedMember is IMethodSymbol addedMethod && removedMethod.Arity != addedMethod.Arity)
            {
                this.context.Add(ApiDifference._TypeParametersChanged(removedMember, addedMember), removedMember);
            }
            else if (HaveSameParameterTypes(removedMember, addedMember))
            {
                // The types are the same, so what differs is how a parameter is passed, which the comparison of the two members tells.
                this.Compare(removedMember, addedMember, ApiSymbols.GetMemberVisibility(removedMember, this.canBeDerived), ApiSymbols.GetMemberVisibility(addedMember, this.canBeDerived));
            }
            else
            {
                this.context.Add(ApiDifference._ParametersChanged(removedMember, addedMember), removedMember);
            }
        }
    }

    private bool IsVisible(ISymbol member)
    {
        return ApiSymbols.GetMemberVisibility(member, this.canBeDerived) != ApiVisibility.NotVisible;
    }

    private bool CanBeOverriddenOutside(ISymbol baseMember)
    {
        return this.baseCanBeDerived && ApiSymbols.CanBeOverridden(baseMember);
    }

    private bool MustBeSet(ISymbol addedMember)
    {
        // The code that creates a type has to set its required members, unless the constructor that it calls says that it sets them.
        return addedMember is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }
            && this.type.InstanceConstructors.Any(x => this.IsVisible(x) && !x.GetAttributes().Any(attribute => ApiAttributes.GetName(attribute) == ApiAttributes.SetsRequiredMembersAttribute));
    }

    private void AddRemoved(ISymbol removedMember)
    {
        if (this.FindInherited(removedMember) != null)
        {
            // The member is still there for all code that used it, because a base class has it. For an override that is the member it overrode.
            if (removedMember.IsOverride)
            {
                this.context.Add(ApiDifference._OverrideChanged(removedMember, false), removedMember);
            }

            return;
        }

        this.context.Add(ApiDifference._MemberRemoved(removedMember), removedMember);
    }

    private ISymbol? FindInherited(ISymbol member)
    {
        if (this.type.TypeKind != TypeKind.Class || member is IMethodSymbol { MethodKind: MethodKind.Constructor })
        {
            return null;
        }

        var signature = GetSignature(member);
        for (var baseClass = this.type.BaseType; baseClass != null; baseClass = baseClass.BaseType)
        {
            foreach (var candidate in baseClass.GetMembers(member.Name))
            {
                if (candidate.Kind == member.Kind
                    && candidate.IsStatic == member.IsStatic
                    && candidate.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal
                    && GetSignature(candidate) == signature)
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private void AddAdded(ISymbol addedMember)
    {
        if (addedMember.IsOverride && ApiSymbols.GetOverridden(addedMember) is { } overriddenMember)
        {
            this.AddAddedOverride(addedMember, overriddenMember);
        }
        else if (addedMember is IFieldSymbol && this.type.TypeKind == TypeKind.Enum && ApiAttributes.IsExhaustive(this.baseType, this.context.Options))
        {
            this.context.Add(ApiDifference._CaseAdded(this.type, addedMember, ApiCaseKind.Marked), this.baseType);
        }
        else
        {
            // A type outside of the assembly that implements the interface or derives from the class has to implement an abstract member.
            this.context.Add(ApiDifference._MemberAdded(addedMember, addedMember.IsAbstract && this.baseCanBeDerived, this.MustBeSet(addedMember)), null);
        }
    }

    private void AddAddedOverride(ISymbol addedMember, ISymbol overriddenMember)
    {
        // Before the override was added, the type had the member that it overrides. What changes is at most how that member can be overridden and what it returns.
        var oldVirtuality = ApiSymbols.GetVirtuality(overriddenMember);
        var newVirtuality = ApiSymbols.GetVirtuality(addedMember);
        if (this.baseCanBeDerived && newVirtuality is ApiVirtuality.Abstract or ApiVirtuality.SealedOverride && oldVirtuality != newVirtuality)
        {
            this.context.Add(ApiDifference._VirtualityChanged(overriddenMember, addedMember, oldVirtuality, newVirtuality), null);
            return;
        }

        var overriddenType = GetReturnType(overriddenMember);
        var addedType = GetReturnType(addedMember);
        if (overriddenType != null && addedType != null && ApiTypeNames.Get(overriddenType) != ApiTypeNames.Get(addedType))
        {
            this.context.Add(ApiDifference._MemberTypeChanged(overriddenMember, addedMember, true), null);
            return;
        }

        this.context.Add(ApiDifference._OverrideChanged(addedMember, true), null);
    }
}
