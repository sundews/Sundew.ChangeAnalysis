// --------------------------------------------------------------------------------------------------------------------
// <copyright file="MemberRulesFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests the rules for changes of members: MA18 to MA31, MI09 to MI11 and PA03.
/// </summary>
public class MemberRulesFixture
{
    private const string Shapes = "public class Shape { public virtual double Area() => 0; } ";
    private const string Money = "public class Money { public static Money operator +(Money left, Money right) => left; ";

    private static readonly ApiCase[] Cases =
    [
        new("MethodIsRemoved", "public class Order { public void Send() { } public void Cancel() { } }", "public class Order { public void Send() { } }", "MA18 M:Order.Cancel"),
        new("MethodIsRenamed", "public class Order { public void Send() { } }", "public class Order { public void Ship() { } }", "MA18 M:Order.Send", "MI09 M:Order.Ship"),
        new("SetterIsRemoved", "public class Order { public string Name { get; set; } = string.Empty; }", "public class Order { public string Name { get; } = string.Empty; }", "MA18 M:Order.set_Name(System.String)"),
        new("EnumMemberIsRemoved", "public enum Level { Low, High }", "public enum Level { Low }", "MA18 F:Level.High"),
        new(
            "ClassLosesItsParameterlessConstructorByDeclaringConstructors",
            "public class Order { }",
            "public class Order { public Order(int number) { } public Order(string name) { } }",
            "MA18 M:Order.#ctor",
            "MI09 M:Order.#ctor(System.Int32)",
            "MI09 M:Order.#ctor(System.String)"),
        new("EnumMemberIsRenamed", "public enum Level { Low, High }", "public enum Level { Low, Top }", "MA18 F:Level.High", "MI10 F:Level.Top"),
        new(
            "MemberOfInterfaceMovesToBaseInterface",
            "public interface IStore { void Save(); }",
            "public interface ISaver { void Save(); } public interface IStore : ISaver { }",
            "MA12 T:IStore",
            "MA18 M:IStore.Save",
            "MI03 T:ISaver"),
        new("PublicMethodBecomesExplicitInterfaceImplementation", "public class Store : IDisposable { public void Dispose() { } }", "public class Store : IDisposable { void IDisposable.Dispose() { } }", "MA18 M:Store.Dispose"),
        new("PublicPropertyBecomesExplicitInterfaceImplementation", "public interface ICounted { int Count { get; } } public class Order : ICounted { public int Count => 0; }", "public interface ICounted { int Count { get; } } public class Order : ICounted { int ICounted.Count => 0; }", "MA18 P:Order.Count"),
        new(
            "PublicImplementationsOfStaticAbstractMembersAreRemoved",
            "public interface ICounted { static abstract int Count { get; } static abstract void Reset(); } public class Order : ICounted { public static int Count => 0; public static void Reset() { } }",
            "public interface ICounted { static abstract int Count { get; } static abstract void Reset(); } public class Order { }",
            "MA11 T:Order",
            "MA18 M:Order.Reset",
            "MA18 P:Order.Count"),
        new("MemberOfTypeThatIsNotPublicIsRemoved", "internal class Order { public void Send() { } }", "internal class Order { }"),
        new("MemberBecomesInternal", "public class Order { public void Send() { } }", "public class Order { internal void Send() { } }", "MA19 M:Order.Send"),
        new("MemberBecomesProtected", "public class Order { public void Send() { } }", "public class Order { protected void Send() { } }", "MA19 M:Order.Send"),
        new("SetterBecomesPrivate", "public class Order { public string Name { get; set; } = string.Empty; }", "public class Order { public string Name { get; private set; } = string.Empty; }", "MA19 M:Order.set_Name(System.String)"),
        new("PropertyBecomesProtected", "public class Order { public string Name { get; set; } = string.Empty; }", "public class Order { protected string Name { get; set; } = string.Empty; }", "MA19 P:Order.Name"),
        new("ProtectedMemberOfSealedClassIsRemoved", "public sealed class Order { internal void Send() { } }", "public sealed class Order { }"),
        new("ProtectedVirtualMemberBecomesPublic", "public class Order { protected virtual void Send() { } }", "public class Order { public virtual void Send() { } }", "MA20 M:Order.Send"),
        new("ProtectedMemberBecomesPublic", "public class Order { protected void Send() { } }", "public class Order { public void Send() { } }", "MI04 M:Order.Send"),
        new("InternalMemberBecomesPublic", "public class Order { internal void Send() { } }", "public class Order { public void Send() { } }", "MI04 M:Order.Send"),
        new("PrivateSetterBecomesPublic", "public class Order { public string Name { get; private set; } = string.Empty; }", "public class Order { public string Name { get; set; } = string.Empty; }", "MI04 M:Order.set_Name(System.String)"),
        new("MemberBecomesStatic", "public class Order { public void Send() { } }", "public class Order { public static void Send() { } }", "MA21 M:Order.Send"),
        new("StaticIsRemovedFromMember", "public class Order { public static void Send() { } }", "public class Order { public void Send() { } }", "MA21 M:Order.Send"),
        new("VirtualMemberBecomesAbstract", "public abstract class Shape { public virtual double Area() => 0; }", "public abstract class Shape { public abstract double Area(); }", "MA22 M:Shape.Area"),
        new("AbstractMemberIsAdded", "public abstract class Shape { }", "public abstract class Shape { public abstract double Area(); }", "MA22 M:Shape.Area"),
        new("AbstractMemberIsAddedToClassThatCannotBeDerivedFromOutside", "public abstract class Shape { internal Shape() { } }", "public abstract class Shape { internal Shape() { } public abstract double Area(); }", "MI09 M:Shape.Area"),
        new("InternalAbstractMemberIsAdded", "public abstract class Shape { }", "public abstract class Shape { internal abstract void Seal(); }", "MA22 M:Shape.Seal"),
        new("AbstractPropertyGainsSetter", "public abstract class Shape { public abstract string Name { get; } }", "public abstract class Shape { public abstract string Name { get; set; } }", "MA22 M:Shape.set_Name(System.String)"),
        new("VirtualIsRemoved", "public class Order { public virtual void Send() { } }", "public class Order { public void Send() { } }", "MA23 M:Order.Send"),
        new("VirtualIsRemovedFromMemberOfClassThatCannotBeDerivedFromOutside", "public class Order { private Order() { } public virtual void Send() { } }", "public class Order { private Order() { } public void Send() { } }"),
        new("AbstractMemberIsNoLongerVirtual", "public abstract class Shape { public abstract double Area(); }", "public abstract class Shape { public double Area() => 0; }", "MA23 M:Shape.Area"),
        new("OverrideIsSealed", Shapes + "public class Square : Shape { public override double Area() => 1; }", Shapes + "public class Square : Shape { public sealed override double Area() => 1; }", "MA23 M:Square.Area"),
        new("SealedOverrideIsAdded", Shapes + "public class Square : Shape { }", Shapes + "public class Square : Shape { public sealed override double Area() => 1; }", "MA23 M:Square.Area"),
        new("VirtualIsAdded", "public class Order { public void Send() { } }", "public class Order { public virtual void Send() { } }", "MA24 M:Order.Send"),
        new("AbstractMemberBecomesVirtual", "public abstract class Shape { public abstract double Area(); }", "public abstract class Shape { public virtual double Area() => 0; }", "MI05 M:Shape.Area"),
        new("SealedIsRemovedFromOverride", Shapes + "public class Square : Shape { public sealed override double Area() => 1; }", Shapes + "public class Square : Shape { public override double Area() => 1; }", "MI05 M:Square.Area"),
        new("OverrideIsAdded", Shapes + "public class Square : Shape { }", Shapes + "public class Square : Shape { public override double Area() => 1; }", "PA03 M:Square.Area"),
        new("OverrideIsRemoved", Shapes + "public class Square : Shape { public override double Area() => 1; }", Shapes + "public class Square : Shape { }", "PA03 M:Square.Area"),
        new("OverrideOfMemberOfObjectIsAdded", "public class Order { }", "public class Order { public override string ToString() => string.Empty; }", "PA03 M:Order.ToString"),
        new("MemberMovesToBaseClass", "public class Animal { } public class Dog : Animal { public void Eat() { } }", "public class Animal { public void Eat() { } } public class Dog : Animal { }", "MI09 M:Animal.Eat"),
        new("InterfaceGainsMember", "public interface IStore { void Save(); }", "public interface IStore { void Save(); void Load(); }", "MA25 M:IStore.Load"),
        new("InterfaceGainsStaticAbstractMember", "public interface IStore { void Save(); }", "public interface IStore { void Save(); static abstract int Count { get; } }", "MA25 P:IStore.Count"),
        new("PropertyOfInterfaceGainsSetter", "public interface IStore { string Name { get; } }", "public interface IStore { string Name { get; set; } }", "MA25 M:IStore.set_Name(System.String)"),
        new("DefaultImplementationIsRemoved", "public interface IStore { void Load() { } }", "public interface IStore { void Load(); }", "MA25 M:IStore.Load"),
        new("DefaultInterfaceMemberIsSealed", "public interface IStore { void Load() { } }", "public interface IStore { sealed void Load() { } }", "MA25 M:IStore.Load"),
        new("InterfaceGainsMemberWithDefaultImplementation", "public interface IStore { void Save(); }", "public interface IStore { void Save(); void Load() { } }", "MI11 M:IStore.Load"),
        new("InterfaceGainsStaticMember", "public interface IStore { void Save(); }", "public interface IStore { void Save(); static int Count => 1; }", "MI11 P:IStore.Count"),
        new("ValueOfConstantChanges", "public class Order { public const int Max = 10; }", "public class Order { public const int Max = 20; }", "MA26 F:Order.Max"),
        new("TextOfConstantChanges", "public class Order { public const string Kind = \"order\"; }", "public class Order { public const string Kind = \"Order\"; }", "MA26 F:Order.Kind"),
        new("ValueOfEnumMemberShifts", "public enum Level { Low, High }", "public enum Level { Low, Medium, High }", "MA26 F:Level.High", "MI10 F:Level.Medium"),
        new("ConstantBecomesStaticReadOnlyField", "public class Order { public const int Max = 10; }", "public class Order { public static readonly int Max = 10; }", "MA27 F:Order.Max"),
        new("StaticReadOnlyFieldBecomesConstant", "public class Order { public static readonly int Max = 10; }", "public class Order { public const int Max = 10; }", "MA27 F:Order.Max"),
        new("FieldBecomesProperty", "public class Order { public int Count; }", "public class Order { public int Count { get; set; } }", "MA28 P:Order.Count"),
        new("PropertyBecomesField", "public class Order { public int Count { get; set; } }", "public class Order { public int Count; }", "MA28 F:Order.Count"),
        new("FieldBecomesReadOnly", "public class Order { public int Count; }", "public class Order { public readonly int Count; }", "MA29 F:Order.Count"),
        new(
            "ReadOnlyIsRemovedFromFieldOfMutableValueType",
            "public struct Point { public int X; } public class Order { public readonly Point Origin; }",
            "public struct Point { public int X; } public class Order { public Point Origin; }",
            "MA29 F:Order.Origin"),
        new("ReadOnlyIsRemovedFromFieldOfReferenceType", "public class Order { public readonly string Name = string.Empty; }", "public class Order { public string Name = string.Empty; }", "MI14 F:Order.Name"),
        new("ReadOnlyIsRemovedFromFieldOfReadOnlyValueType", "public class Order { public readonly int Count; }", "public class Order { public int Count; }", "MI14 F:Order.Count"),
        new("SetBecomesInit", "public class Order { public string Name { get; set; } = string.Empty; }", "public class Order { public string Name { get; init; } = string.Empty; }", "MA30 P:Order.Name"),
        new("InitBecomesSet", "public class Order { public string Name { get; init; } = string.Empty; }", "public class Order { public string Name { get; set; } = string.Empty; }", "MA30 P:Order.Name"),
        new("PropertyBecomesRequired", "public class Order { public string Name { get; set; } = string.Empty; }", "public class Order { public required string Name { get; set; } }", "MA30 P:Order.Name"),
        new("FieldBecomesRequired", "public class Order { public string Name = string.Empty; }", "public class Order { public required string Name; }", "MA30 F:Order.Name"),
        new("RequiredPropertyIsAdded", "public class Order { }", "public class Order { public required string Name { get; set; } }", "MA30 P:Order.Name"),
        new("RequiredFieldIsAddedToStruct", "public struct Point { public int X; }", "public struct Point { public int X; public required int Y; }", "MA30 F:Point.Y"),
        new(
            "RequiredPropertyIsAddedTogetherWithConstructorThatSetsIt",
            "public class Order { public Order() { } }",
            "public class Order { [SetsRequiredMembers] public Order() { this.Name = string.Empty; } public required string Name { get; set; } }",
            "MI19 M:Order.#ctor",
            "MI09 P:Order.Name"),
        new("RequiredIsRemoved", "public class Order { public required string Name { get; set; } }", "public class Order { public string Name { get; set; } = string.Empty; }", "MI13 P:Order.Name"),
        new(
            "ImplicitConversionBecomesExplicit",
            "public class Money { public static implicit operator int(Money money) => 0; }",
            "public class Money { public static explicit operator int(Money money) => 0; }",
            "MA31 M:Money.op_Explicit(Money)~System.Int32"),
        new(
            "ExplicitConversionBecomesImplicit",
            "public class Money { public static explicit operator int(Money money) => 0; }",
            "public class Money { public static implicit operator int(Money money) => 0; }",
            "MA31 M:Money.op_Implicit(Money)~System.Int32"),
        new("CheckedOperatorIsRemoved", Money + "public static Money operator checked +(Money left, Money right) => left; }", Money + "}", "MA31 M:Money.op_CheckedAddition(Money,Money)"),
        new(
            "ExtensionPropertyIsRemoved",
            "public static class Texts { extension(string text) { public int Size => text.Length; public int Half => text.Length / 2; } }",
            "public static class Texts { extension(string text) { public int Size => text.Length; } }",
            "MA18 M:Texts.get_Half(System.String)"),
        new(
            "ExtensionPropertyIsAdded",
            "public static class Texts { extension(string text) { public int Size => text.Length; } }",
            "public static class Texts { extension(string text) { public int Size => text.Length; public int Half => text.Length / 2; } }",
            "MI09 M:Texts.get_Half(System.String)"),
        new("MethodIsAdded", "public class Order { public void Send() { } }", "public class Order { public void Send() { } public void Cancel() { } }", "MI09 M:Order.Cancel"),
        new("OverloadIsAdded", "public class Order { public void Send() { } }", "public class Order { public void Send() { } public void Send(int priority) { } }", "MI09 M:Order.Send(System.Int32)"),
        new("SetterIsAdded", "public class Order { public string Name { get; } = string.Empty; }", "public class Order { public string Name { get; set; } = string.Empty; }", "MI09 M:Order.set_Name(System.String)"),
        new("ConstructorIsAdded", "public class Order { public Order() { } }", "public class Order { public Order() { } public Order(int number) { } }", "MI09 M:Order.#ctor(System.Int32)"),
        new("OperatorIsAdded", "public class Money { }", Money + "}", "MI09 M:Money.op_Addition(Money,Money)"),
        new("FieldIsAddedToStructWithoutFields", "public struct Empty;", "public struct Empty { public int Value; }", "MI09 F:Empty.Value"),
        new("EnumMemberIsAdded", "public enum Level { Low, High }", "public enum Level { Low, High, Higher }", "MI10 F:Level.Higher"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_MemberChanges_Then_FindingsOfSourcesAndOfAssembliesShouldBeTheExpectedOnes(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal(apiCase.Expected);
        result.FromAssemblies.Should().Equal(apiCase.FromAssemblies ?? apiCase.Expected);
        result.FromChangeSet.Should().Equal(apiCase.Expected);
    }
}
