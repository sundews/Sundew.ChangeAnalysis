// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GenericsAndNullabilityRulesFixture.cs" company="Sundews">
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
/// Tests the rules for changes of type parameters and of nullability: MA42 to MA45, MI15 and MI16.
/// </summary>
public class GenericsAndNullabilityRulesFixture
{
    private static readonly ApiCase[] Cases =
    [
        new("TypeGainsItsFirstTypeParameter", "public class Box { }", "public class Box<T> { }", "MA42 T:Box`1"),
        new("TypeGainsTypeParameter", "public class Box<T> { }", "public class Box<T, TOther> { }", "MA42 T:Box`2"),
        new("MethodGainsTypeParameter", "public class Box { public void Put<T>(T item) { } }", "public class Box { public void Put<T, TOther>(T item) { } }", "MA42 M:Box.Put``2(``0)"),
        new("TypeParametersAreReordered", "public class Map<TKey, TValue> { }", "public class Map<TValue, TKey> { }", "MA42 T:Map`2"),
        new("TypeParameterIsRenamed", "public class Box<T> { public T? Get() => default; public void Put(T item) { } }", "public class Box<TItem> { public TItem? Get() => default; public void Put(TItem item) { } }"),
        new("ConstraintIsAdded", "public class Box<T> { }", "public class Box<T> where T : class { }", "MA43 T:Box`1<T>"),
        new("InterfaceConstraintIsAdded", "public class Box<T> { }", "public class Box<T> where T : IDisposable { }", "MA43 T:Box`1<T>"),
        new("ConstructorConstraintIsAdded", "public class Box<T> { }", "public class Box<T> where T : new() { }", "MA43 T:Box`1<T>"),
        new("ConstraintOfMethodIsAdded", "public class Box { public void Put<T>(T item) { } }", "public class Box { public void Put<T>(T item) where T : struct { } }", "MA43 M:Box.Put``1(``0)<T>"),
        new("ConstraintIsReplaced", "public class Box<T> where T : IDisposable { }", "public class Box<T> where T : IComparable { }", "MA43 T:Box`1<T>"),
        new(
            "ConstraintOfVirtualMethodIsRemoved",
            "public class Box { public virtual void Put<T>(T item) where T : IDisposable { } }",
            "public class Box { public virtual void Put<T>(T item) { } }",
            "MA43 M:Box.Put``1(``0)<T>"),
        new(
            "ConstraintOfMethodOfInterfaceIsRemoved",
            "public interface IBox { void Put<T>(T item) where T : IDisposable; }",
            "public interface IBox { void Put<T>(T item); }",
            "MA43 M:IBox.Put``1(``0)<T>"),
        new("AllowsRefStructIsRemoved", "public class Box<T> where T : allows ref struct { }", "public class Box<T> { }", "MA43 T:Box`1<T>"),
        new("VarianceIsRemoved", "public interface ISource<out T> { T Get(); }", "public interface ISource<T> { T Get(); }", "MA44 T:ISource`1<T>"),
        new("VarianceIsReversed", "public interface IPipe<out T> { }", "public interface IPipe<in T> { }", "MA44 T:IPipe`1<T>"),
        new("ParameterStopsAcceptingNull", "public class Order { public void Send(string? note) { } }", "public class Order { public void Send(string note) { } }", "MA45 M:Order.Send(System.String)[note]"),
        new("ReturnValueStartsAllowingNull", "public class Order { public string Name() => string.Empty; }", "public class Order { public string? Name() => null; }", "MA45 M:Order.Name"),
        new("OutParameterStartsAllowingNull", "public class Order { public void Get(out string value) { value = string.Empty; } }", "public class Order { public void Get(out string? value) { value = null; } }", "MA45 M:Order.Get(System.String@)[value]"),
        new("PropertyThatIsReadAndWrittenStopsAllowingNull", "public class Order { public string? Note { get; set; } }", "public class Order { public string Note { get; set; } = string.Empty; }", "MA45 P:Order.Note"),
        new("PropertyThatIsReadAndWrittenStartsAllowingNull", "public class Order { public string Note { get; set; } = string.Empty; }", "public class Order { public string? Note { get; set; } }", "MA45 P:Order.Note"),
        new("PropertyThatIsOnlyReadStartsAllowingNull", "public class Order { public string Note => string.Empty; }", "public class Order { public string? Note => null; }", "MA45 P:Order.Note"),
        new("FieldStartsAllowingNull", "public class Order { public string Note = string.Empty; }", "public class Order { public string? Note; }", "MA45 F:Order.Note"),
        new("RefParameterStartsAcceptingNull", "public class Order { public void Swap(ref string note) { } }", "public class Order { public void Swap(ref string? note) { } }", "MA45 M:Order.Swap(System.String@)[note]"),
        new("TypeArgumentOfParameterStartsAllowingNull", "public class Order { public void Send(List<string> notes) { } }", "public class Order { public void Send(List<string?> notes) { } }", "MA45 M:Order.Send(System.Collections.Generic.List{System.String})[notes]"),
        new(
            "NotNullWhenIsRemoved",
            "public class Order { public bool TryGet([NotNullWhen(true)] out string? value) { value = null; return false; } }",
            "public class Order { public bool TryGet(out string? value) { value = null; return false; } }",
            "MA45 M:Order.TryGet(System.String@)[value]"),
        new("MaybeNullIsAddedToReturnValue", "public class Order { public T Find<T>() => default!; }", "public class Order { [return: MaybeNull] public T Find<T>() => default; }", "MA45 M:Order.Find``1"),
        new("AllowNullIsRemoved", "public class Order { public void Send([AllowNull] string note) { } }", "public class Order { public void Send(string note) { } }", "MA45 M:Order.Send(System.String)[note]"),
        new("DoesNotReturnIsRemoved", "public class Order { [DoesNotReturn] public void Fail() => throw new InvalidOperationException(); }", "public class Order { public void Fail() => throw new InvalidOperationException(); }", "MA45 M:Order.Fail"),
        new("ParameterOfVirtualMemberStartsAcceptingNull", "public class Order { public virtual void Send(string note) { } }", "public class Order { public virtual void Send(string? note) { } }", "MA45 M:Order.Send(System.String)[note]"),
        new("ReturnValueOfMemberOfInterfaceStopsAllowingNull", "public interface IStore { string? Name(); }", "public interface IStore { string Name(); }", "MA45 M:IStore.Name"),
        new("PropertyOfInterfaceThatIsOnlyReadStopsAllowingNull", "public interface IStore { string? Name { get; } }", "public interface IStore { string Name { get; } }", "MA45 P:IStore.Name"),
        new("NotNullConstraintIsAdded", "public class Box<T> { }", "public class Box<T> where T : notnull { }", "MA45 T:Box`1<T>"),
        new("ClassConstraintStopsAcceptingNullableTypes", "public class Box<T> where T : class? { }", "public class Box<T> where T : class { }", "MA45 T:Box`1<T>"),
        new("ConstraintIsRemoved", "public class Box<T> where T : class { }", "public class Box<T> { }", "MI15 T:Box`1<T>"),
        new("ConstraintOfMethodIsRemoved", "public class Box { public void Put<T>(T item) where T : IDisposable { } }", "public class Box { public void Put<T>(T item) { } }", "MI15 M:Box.Put``1(``0)<T>"),
        new("AllowsRefStructIsAdded", "public class Box<T> { }", "public class Box<T> where T : allows ref struct { }", "MI15 T:Box`1<T>"),
        new("VarianceIsAdded", "public interface ISource<T> { T Get(); }", "public interface ISource<out T> { T Get(); }", "MI15 T:ISource`1<T>"),
        new("ParameterStartsAcceptingNull", "public class Order { public void Send(string note) { } }", "public class Order { public void Send(string? note) { } }", "MI16 M:Order.Send(System.String)[note]"),
        new("ReturnValueStopsAllowingNull", "public class Order { public string? Name() => null; }", "public class Order { public string Name() => string.Empty; }", "MI16 M:Order.Name"),
        new("PropertyThatIsOnlyReadStopsAllowingNull", "public class Order { public string? Note => null; }", "public class Order { public string Note => string.Empty; }", "MI16 P:Order.Note"),
        new(
            "NotNullWhenIsAdded",
            "public class Order { public bool TryGet(out string? value) { value = null; return false; } }",
            "public class Order { public bool TryGet([NotNullWhen(true)] out string? value) { value = null; return false; } }",
            "MI16 M:Order.TryGet(System.String@)[value]"),
        new("NotNullConstraintIsRemoved", "public class Box<T> where T : notnull { }", "public class Box<T> { }", "MI16 T:Box`1<T>"),
        new("ClassConstraintStartsAcceptingNullableTypes", "public class Box<T> where T : class { }", "public class Box<T> where T : class? { }", "MI16 T:Box`1<T>"),
        new(
            "AnnotationsAreAddedWhereThereWereNone",
            "#nullable disable\npublic class Order { public string Name(string note) => note; }",
            "public class Order { public string Name(string note) => note; }",
            "MI16 M:Order.Name(System.String)",
            "MI16 M:Order.Name(System.String)[note]"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_TypeParameterOrNullabilityChanges_Then_FindingsOfSourcesAndOfAssembliesShouldBeTheExpectedOnes(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal(apiCase.Expected);
        result.FromAssemblies.Should().Equal(apiCase.FromAssemblies ?? apiCase.Expected);
        result.FromChangeSet.Should().Equal(apiCase.Expected);
    }
}
