// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SignatureRulesFixture.cs" company="Sundews">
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
/// Tests the rules for changes of signatures: MA32 to MA41 and MI12 to MI14.
/// </summary>
public class SignatureRulesFixture
{
    private const string Animals = "public class Animal; public class Dog : Animal; public class Shelter { public virtual Animal Get() => new Animal(); } ";

    private static readonly ApiCase[] Cases =
    [
        new("ReturnTypeChanges", "public class Order { public int Total() => 0; }", "public class Order { public long Total() => 0; }", "MA32 M:Order.Total"),
        new("ReturnTypeOfMemberOfGenericTypeChanges", "public class Box<T> { public T? Get() => default; }", "public class Box<T> { public int Get() => 0; }", "MA32 M:Box`1.Get"),
        new(
            "TypeArgumentOfReturnTypeChanges",
            "public class Map<TKey, TValue> { public Dictionary<TKey, TValue>? Get() => null; }",
            "public class Map<TKey, TValue> { public Dictionary<TValue, TKey>? Get() => null; }",
            "MA32 M:Map`2.Get"),
        new("TypeOfPropertyChanges", "public class Order { public int Count { get; set; } }", "public class Order { public long Count { get; set; } }", "MA32 P:Order.Count"),
        new("TypeOfFieldChanges", "public class Order { public int Count; }", "public class Order { public long Count; }", "MA32 F:Order.Count"),
        new("TypeOfEventChanges", "public class Order { public event EventHandler? Changed; }", "public class Order { public event Action? Changed; }", "MA32 E:Order.Changed"),
        new("TypeOfIndexerChanges", "public class Order { public int this[int index] => 0; }", "public class Order { public long this[int index] => 0; }", "MA32 P:Order.Item(System.Int32)"),
        new("ReturnValueBecomesReference", "public class Order { private int total; public int Total() => this.total; }", "public class Order { private int total; public ref int Total() => ref this.total; }", "MA32 M:Order.Total"),
        new("ObjectBecomesDynamic", "public class Order { public object Get() => 1; }", "public class Order { public dynamic Get() => 1; }", "MA32 M:Order.Get"),
        new("ParameterIsAdded", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(int priority, string note) { } }", "MA33 M:Order.Send(System.Int32,System.String)"),
        new("OptionalParameterIsAdded", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(int priority, string note = \"\") { } }", "MA33 M:Order.Send(System.Int32,System.String)"),
        new("ParameterIsRemoved", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send() { } }", "MA33 M:Order.Send"),
        new("ParametersAreReordered", "public class Order { public void Send(int priority, string note) { } }", "public class Order { public void Send(string note, int priority) { } }", "MA33 M:Order.Send(System.String,System.Int32)"),
        new("TypeOfParameterChanges", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(long priority) { } }", "MA33 M:Order.Send(System.Int64)"),
        new("ParameterOfConstructorChanges", "public class Order { public Order(int number) { } }", "public class Order { public Order(long number) { } }", "MA33 M:Order.#ctor(System.Int64)"),
        new("ClassDeclaresItsFirstConstructor", "public class Order { }", "public class Order { public Order(int number) { } }", "MA33 M:Order.#ctor(System.Int32)"),
        new("ParameterOfIndexerChanges", "public class Order { public int this[int index] => 0; }", "public class Order { public int this[string name] => 0; }", "MA33 P:Order.Item(System.String)"),
        new(
            "ParameterOfOneOverloadChanges",
            "public class Order { public void Send(int priority) { } public void Send(string note) { } }",
            "public class Order { public void Send(long priority) { } public void Send(string note) { } }",
            "MA33 M:Order.Send(System.Int64)"),
        new(
            "ParametersOfTwoOverloadsChange",
            "public class Order { public void Send(int priority) { } public void Send(string note) { } }",
            "public class Order { public void Send(long priority) { } public void Send(char note) { } }",
            "MA18 M:Order.Send(System.Int32)",
            "MA18 M:Order.Send(System.String)",
            "MI09 M:Order.Send(System.Char)",
            "MI09 M:Order.Send(System.Int64)"),
        new("CollectionTypeOfParamsChanges", "public class Order { public void Send(params int[] numbers) { } }", "public class Order { public void Send(params ReadOnlySpan<int> numbers) { } }", "MA33 M:Order.Send(System.ReadOnlySpan{System.Int32})"),
        new(
            "TypeThatStaticExtensionMemberExtendsChanges",
            "public static class Texts { extension(string) { public static string Blank => string.Empty; } }",
            "public static class Texts { extension(object) { public static string Blank => string.Empty; } }",
            "MA33 M:Texts.get_Blank"),
        new(
            "TypeThatExtensionPropertyExtendsChanges",
            "public static class Texts { extension(string text) { public int Size => 1; } }",
            "public static class Texts { extension(object text) { public int Size => 1; } }",
            "MA33 M:Texts.get_Size(System.Object)"),
        new("RefIsAdded", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(ref int priority) { } }", "MA34 M:Order.Send(System.Int32@)[priority]"),
        new("OutBecomesRef", "public class Order { public void Get(out int value) { value = 0; } }", "public class Order { public void Get(ref int value) { } }", "MA34 M:Order.Get(System.Int32@)[value]"),
        new("InBecomesRefReadOnly", "public class Order { public void Send(in int priority) { } }", "public class Order { public void Send(ref readonly int priority) { } }", "MA34 M:Order.Send(System.Int32@)[priority]"),
        new(
            "RefBecomesRefReadOnlyOnVirtualMember",
            "public class Order { public virtual void Send(ref int priority) { } }",
            "public class Order { public virtual void Send(ref readonly int priority) { } }",
            "MA34 M:Order.Send(System.Int32@)[priority]"),
        new("ScopedIsRemoved", "public class Order { public void Send(scoped ref int priority) { } }", "public class Order { public void Send(ref int priority) { } }", "MA34 M:Order.Send(System.Int32@)[priority]"),
        new("ParameterIsRenamed", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(int urgency) { } }", "MA35 M:Order.Send(System.Int32)[urgency]"),
        new("CaseOfParameterNameChanges", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(int Priority) { } }", "MA35 M:Order.Send(System.Int32)[Priority]"),
        new("ParameterOfDelegateIsRenamed", "public delegate int Parse(string text);", "public delegate int Parse(string value);", "MA35 M:Parse.Invoke(System.String)[value]"),
        new(
            "PositionalParameterOfRecordIsRenamed",
            "public sealed record Money(int Amount);",
            "public sealed record Money(int Value);",
            "MA35 M:Money.#ctor(System.Int32)[Value]",
            "MA35 M:Money.Deconstruct(System.Int32@)[Value]",
            "MA18 P:Money.Amount",
            "MI09 P:Money.Value"),
        new("ParameterOfIndexerIsRenamed", "public class Order { public int this[int index] => 0; }", "public class Order { public int this[int position] => 0; }", "MA35 P:Order.Item(System.Int32)[position]"),
        new(
            "ParameterOfOperatorIsRenamed",
            "public class Money { public static Money operator +(Money left, Money right) => left; }",
            "public class Money { public static Money operator +(Money first, Money second) => first; }"),
        new("DefaultValueIsRemoved", "public class Order { public void Send(int priority = 1) { } }", "public class Order { public void Send(int priority) { } }", "MA36 M:Order.Send(System.Int32)[priority]"),
        new("DefaultValueChanges", "public class Order { public void Send(int priority = 1) { } }", "public class Order { public void Send(int priority = 2) { } }", "MA36 M:Order.Send(System.Int32)[priority]"),
        new("ParamsIsRemoved", "public class Order { public void Send(params int[] numbers) { } }", "public class Order { public void Send(int[] numbers) { } }", "MA37 M:Order.Send(System.Int32[])[numbers]"),
        new(
            "RefReturnBecomesRefReadOnly",
            "public class Order { private int total; public ref int Total() => ref this.total; }",
            "public class Order { private int total; public ref readonly int Total() => ref this.total; }",
            "MA38 M:Order.Total"),
        new(
            "RefReadOnlyReturnOfVirtualMemberBecomesRef",
            "public class Order { private int total; public virtual ref readonly int Total() => ref this.total; }",
            "public class Order { private int total; public virtual ref int Total() => ref this.total; }",
            "MA38 M:Order.Total"),
        new("ThisIsRemoved", "public static class Numbers { public static int Twice(this int value) => value * 2; }", "public static class Numbers { public static int Twice(int value) => value * 2; }", "MA39 M:Numbers.Twice(System.Int32)"),
        new(
            "OverloadResolutionPriorityIsAdded",
            "public class Order { public void Send(int priority) { } public void Send(long priority) { } }",
            "public class Order { public void Send(int priority) { } [OverloadResolutionPriority(1)] public void Send(long priority) { } }",
            "MA40 M:Order.Send(System.Int64)"),
        new(
            "OverloadResolutionPriorityChanges",
            "public class Order { public void Send(int priority) { } [OverloadResolutionPriority(1)] public void Send(long priority) { } }",
            "public class Order { public void Send(int priority) { } [OverloadResolutionPriority(2)] public void Send(long priority) { } }",
            "MA40 M:Order.Send(System.Int64)"),
        new("NamesOfTupleElementsOfReturnValueChange", "public class Order { public (int Sum, int Count) Totals() => (0, 0); }", "public class Order { public (int Total, int Count) Totals() => (0, 0); }", "MA41 M:Order.Totals"),
        new(
            "NamesOfTupleElementsOfParameterChange",
            "public class Order { public void Send((int Low, int High) range) { } }",
            "public class Order { public void Send((int Min, int Max) range) { } }",
            "MA41 M:Order.Send(System.ValueTuple{System.Int32,System.Int32})[range]"),
        new("NamesOfTupleElementsOfPropertyAreRemoved", "public class Order { public (int Sum, int Count) Totals => (0, 0); }", "public class Order { public (int, int) Totals => (0, 0); }", "MA41 P:Order.Totals"),
        new(
            "OverrideReturnsMoreDerivedType",
            Animals + "public class DogShelter : Shelter { public override Animal Get() => new Dog(); }",
            Animals + "public class DogShelter : Shelter { public override Dog Get() => new Dog(); }",
            "MI12 M:DogShelter.Get"),
        new(
            "OverrideThatReturnsMoreDerivedTypeIsAdded",
            Animals + "public class DogShelter : Shelter { }",
            Animals + "public class DogShelter : Shelter { public override Dog Get() => new Dog(); }",
            "MI12 M:DogShelter.Get"),
        new("ParamsIsAdded", "public class Order { public void Send(int[] numbers) { } }", "public class Order { public void Send(params int[] numbers) { } }", "MI13 M:Order.Send(System.Int32[])[numbers]"),
        new("DefaultValueIsAdded", "public class Order { public void Send(int priority) { } }", "public class Order { public void Send(int priority = 1) { } }", "MI13 M:Order.Send(System.Int32)[priority]"),
        new("RefBecomesRefReadOnly", "public class Order { public void Send(ref int priority) { } }", "public class Order { public void Send(ref readonly int priority) { } }", "MI13 M:Order.Send(System.Int32@)[priority]"),
        new("ScopedIsAdded", "public class Order { public void Send(ref int priority) { } }", "public class Order { public void Send(scoped ref int priority) { } }", "MI13 M:Order.Send(System.Int32@)[priority]"),
        new("ThisIsAdded", "public static class Numbers { public static int Twice(int value) => value * 2; }", "public static class Numbers { public static int Twice(this int value) => value * 2; }", "MI13 M:Numbers.Twice(System.Int32)"),
        new(
            "RefReadOnlyReturnBecomesRef",
            "public class Order { private int total; public ref readonly int Total() => ref this.total; }",
            "public class Order { private int total; public ref int Total() => ref this.total; }",
            "MI14 M:Order.Total"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_SignatureChanges_Then_FindingsOfSourcesAndOfAssembliesShouldBeTheExpectedOnes(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal(apiCase.Expected);
        result.FromAssemblies.Should().Equal(apiCase.FromAssemblies ?? apiCase.Expected);
        result.FromChangeSet.Should().Equal(apiCase.Expected);
    }
}
