// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TypeRulesFixture.cs" company="Sundews">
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
/// Tests the rules for changes of types: MA05 to MA17 and MI03 to MI08.
/// </summary>
public class TypeRulesFixture
{
    private const string DiscriminatedUnion = "namespace Sundew.DiscriminatedUnions { public sealed class DiscriminatedUnion : Attribute; } ";

    private static readonly ApiCase[] Cases =
    [
        new("TypeIsRemoved", "public class Order; public class Line;", "public class Order;", "MA05 T:Line"),
        new("TypeIsRenamed", "public class Order;", "public class Purchase;", "MA05 T:Order", "MI03 T:Purchase"),
        new("TypeMovesToAnotherNamespace", "namespace Shop { public class Order; }", "namespace Store { public class Order; }", "MA05 T:Shop.Order", "MI03 T:Store.Order"),
        new("TypeIsRemovedWithItsNestedTypes", "public class Order { public class Line; } public class Other;", "public class Other;", "MA05 T:Order"),
        new("TypeBecomesInternal", "public class Order { public void Send() { } }", "internal class Order { public void Send() { } }", "MA06 T:Order"),
        new("NestedTypeBecomesProtected", "public class Order { public class Line; }", "public class Order { protected class Line; }", "MA06 T:Order.Line"),
        new("InternalTypeChanges", "internal class Order { public void Send() { } }", "internal class Order { }"),
        new("ClassBecomesStruct", "public class Money { public int Amount; }", "public struct Money { public int Amount; }", "MA07 T:Money"),
        new("StructBecomesRefStruct", "public struct Cursor { public int Position; }", "public ref struct Cursor { public int Position; }", "MA07 T:Cursor"),
        new("EnumBecomesClass", "public enum Level { Low }", "public class Level { public const int Low = 0; }", "MA07 T:Level", "MA32 F:Level.Low"),
        new("ReadOnlyIsRemovedFromStruct", "public readonly struct Meters { public double Value => 1; }", "public struct Meters { public double Value => 1; }", "MA08 T:Meters"),
        new("ReadOnlyIsRemovedFromMemberOfStruct", "public struct Counter { private int count; public readonly int Get() => this.count; }", "public struct Counter { private int count; public int Get() => this.count; }", "MA08 M:Counter.Get"),
        new(
            "AutoPropertyOfStructBecomesFullProperty",
            "public struct Point { public int X { get; set; } }",
            "public struct Point { private int x; public int X { get => this.x; set => this.x = value; } }",
            "MA08 P:Point.X"),
        new("ClassIsSealed", "public class Order { }", "public sealed class Order { }", "MA09 T:Order"),
        new("ClassWithProtectedMemberIsSealed", "public class Order { protected void Send() { } }", "public sealed class Order { private void Send() { } }", "MA09 T:Order", "MA19 M:Order.Send"),
        new("ClassIsMadeStatic", "public class Tools { public static void Run() { } }", "public static class Tools { public static void Run() { } }", "MA09 T:Tools", "MA18 M:Tools.#ctor"),
        new("ClassIsMadeAbstract", "public class Shape { }", "public abstract class Shape { }", "MA09 T:Shape", "MA19 M:Shape.#ctor"),
        new("ClassWithoutAccessibleConstructorIsSealed", "public class Order { private Order() { } }", "public sealed class Order { private Order() { } }", "PA05 T:Order"),
        new("ClassThatCannotBeCreatedIsMadeAbstract", "public class Shape { protected Shape() { } }", "public abstract class Shape { protected Shape() { } }", "PA05 T:Shape"),
        new("BaseClassIsRemoved", "public class Animal; public class Dog : Animal;", "public class Animal; public class Dog;", "MA10 T:Dog"),
        new("BaseClassOfAnotherAssemblyIsReplaced", "public class Numbers : List<int>;", "public class Numbers : System.Collections.ObjectModel.Collection<int>;", "MA10 T:Numbers", "MI06 T:Numbers"),
        new("InterfaceIsRemoved", "public class Store : IDisposable { public void Dispose() { } }", "public class Store { public void Dispose() { } }", "MA11 T:Store"),
        new(
            "InterfaceIsStillThereThroughAnotherInterface",
            "public interface IStore : IDisposable; public class Store : IStore, IDisposable { public void Dispose() { } }",
            "public interface IStore : IDisposable; public class Store : IStore { public void Dispose() { } }"),
        new("InterfaceGainsBaseInterface", "public interface IStore { }", "public interface IStore : IDisposable { }", "MA12 T:IStore"),
        new("UnderlyingTypeOfEnumChanges", "public enum Level { Low }", "public enum Level : byte { Low }", "MA13 T:Level"),
        new("StructGainsItsFirstNonPublicField", "public struct Point { public int X; }", "public struct Point { public int X; private int y; }", "MA15 T:Point"),
        new("StructWithNonPublicFieldGainsAnother", "public struct Point { private int x; }", "public struct Point { private int x; private int y; }"),
        new("StructBecomesManaged", "public struct Name { private int length; }", "public struct Name { private int length; private string? text; }", "MA15 T:Name"),
        new(
            "UnionGainsCase",
            "public record Cat; public record Dog; public record Bird; public union Pet(Cat, Dog);",
            "public record Cat; public record Dog; public record Bird; public union Pet(Cat, Dog, Bird);",
            "MA16 T:Pet",
            "MI09 M:Pet.#ctor(Bird)"),
        new(
            "UnionLosesCase",
            "public record Cat; public record Dog; public record Bird; public union Pet(Cat, Dog, Bird);",
            "public record Cat; public record Dog; public record Bird; public union Pet(Cat, Dog);",
            "MA16 T:Pet",
            "MA18 M:Pet.#ctor(Bird)"),
        new(
            "ClosedHierarchyGainsType",
            "public closed record Result { public sealed record Ok : Result; }",
            "public closed record Result { public sealed record Ok : Result; public sealed record Failed : Result; }",
            "MA16 T:Result",
            "MI03 T:Result.Failed"),
        new(
            "ClosedHierarchyLosesType",
            "public closed record Result { public sealed record Ok : Result; public sealed record Failed : Result; }",
            "public closed record Result { public sealed record Ok : Result; }",
            "MA16 T:Result",
            "MA05 T:Result.Failed"),
        new("ClosedIsRemoved", "public closed class Result { public sealed class Ok : Result; }", "public abstract class Result { public sealed class Ok : Result; }", "MA16 T:Result"),
        new("ClosedIsAdded", "public abstract class Result { public sealed class Ok : Result; }", "public closed class Result { public sealed class Ok : Result; }", "MA16 T:Result"),
        new(
            "TypeThatAnAttributeMarksAsExhaustiveGainsCase",
            DiscriminatedUnion + "[Sundew.DiscriminatedUnions.DiscriminatedUnion] public abstract class Result { public sealed class Ok : Result; }",
            DiscriminatedUnion + "[Sundew.DiscriminatedUnions.DiscriminatedUnion] public abstract class Result { public sealed class Ok : Result; public sealed class Failed : Result; }",
            "MI03 T:Result.Failed",
            "MA17 T:Result"),
        new(
            "EnumThatAnAttributeMarksAsExhaustiveGainsMember",
            DiscriminatedUnion + "[Sundew.DiscriminatedUnions.DiscriminatedUnion] public enum Level { Low, High }",
            DiscriminatedUnion + "[Sundew.DiscriminatedUnions.DiscriminatedUnion] public enum Level { Low, High, Higher }",
            "MA17 T:Level"),
        new("TypeIsAdded", "public class Order;", "public class Order; public class Line;", "MI03 T:Line"),
        new("NestedTypeIsAdded", "public class Order;", "public class Order { public class Line; }", "MI03 T:Order.Line"),
        new("InternalTypeBecomesPublic", "internal class Order;", "public class Order;", "MI04 T:Order"),
        new("ProtectedNestedTypeBecomesPublic", "public class Order { protected class Line; }", "public class Order { public class Line; }", "MI04 T:Order.Line"),
        new("ClassIsUnsealed", "public sealed class Order;", "public class Order;", "MI05 T:Order"),
        new("AbstractIsRemovedFromClass", "public abstract class Shape;", "public class Shape;", "MI05 T:Shape", "MI04 M:Shape.#ctor"),
        new("StaticIsRemovedFromClass", "public static class Tools;", "public class Tools;", "MI05 T:Tools", "MI09 M:Tools.#ctor"),
        new("InterfaceIsAdded", "public class Store { public void Dispose() { } }", "public class Store : IDisposable { public void Dispose() { } }", "MI06 T:Store"),
        new("BaseClassIsInserted", "public class Animal; public class Dog : Animal;", "public class Animal; public class Pet : Animal; public class Dog : Pet;", "MI06 T:Dog", "MI03 T:Pet"),
        new("StructBecomesReadOnly", "public struct Meters { public double Value => 1; }", "public readonly struct Meters { public double Value => 1; }", "MI07 T:Meters"),
        new("MemberOfStructBecomesReadOnly", "public struct Counter { private int count; public int Get() => this.count; }", "public struct Counter { private int count; public readonly int Get() => this.count; }", "MI07 M:Counter.Get"),
        new("ReturnTypeOfDelegateChanges", "public delegate int Parse(string text);", "public delegate long Parse(string text);", "MA32 M:Parse.Invoke(System.String)"),
        new("DelegateGainsParameter", "public delegate int Parse(string text);", "public delegate int Parse(string text, int radix);", "MA33 M:Parse.Invoke(System.String,System.Int32)"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_TypeChanges_Then_FindingsOfSourcesAndOfAssembliesShouldBeTheExpectedOnes(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal(apiCase.Expected);
        result.FromAssemblies.Should().Equal(apiCase.FromAssemblies ?? apiCase.Expected);
        result.FromChangeSet.Should().Equal(apiCase.Expected);
    }

    [Test]
    public void Compare_When_ClassBecomesRecord_Then_ItShouldBeAMinorChange()
    {
        var apiCase = new ApiCase(
            "ClassBecomesRecord",
            "public class Money { public Money(int amount) { this.Amount = amount; } public int Amount { get; init; } }",
            "public record Money(int Amount);");

        var result = TestApi.Compare(apiCase);

        // A record brings members of its own, which are added, and each of them is a minor change too.
        result.FromSources.Should().StartWith("MI08 T:Money").And.OnlyContain(x => x.StartsWith("MI") || x.StartsWith("PA") || x == "MA35 M:Money.#ctor(System.Int32)[Amount]");
        result.FromAssemblies.Should().Equal(result.FromSources);
    }

    [Test]
    public void Compare_When_RecordBecomesClass_Then_ItShouldBeAMajorChange()
    {
        var apiCase = new ApiCase(
            "RecordBecomesClass",
            "public record Money(int Amount);",
            "public class Money { public Money(int Amount) { this.Amount = Amount; } public int Amount { get; init; } }");

        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().StartWith("MA07 T:Money").And.Contain("MA11 T:Money").And.Contain("MA18 M:Money.Deconstruct(System.Int32@)");
        result.FromAssemblies.Should().Equal(result.FromSources);
    }
}
