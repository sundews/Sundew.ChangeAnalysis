// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SameApiFixture.cs" company="Sundews">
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
/// Tests changes that leave the public API as it is: the same API written differently, and changes of what is not public API.
/// What such a change means for a version is not decided by comparing the API.
/// </summary>
public class SameApiFixture
{
    private static readonly ApiCase[] Cases =
    [
        new("NothingChanges", "public class Order { public void Send() { } }", "public class Order { public void Send() { } }"),
        new("BodyChanges", "public class Order { public int Total() => 1; }", "public class Order { public int Total() => 2; }"),
        new("ExpressionBodyBecomesBlock", "public class Order { public int Total() => 1; }", "public class Order { public int Total() { return 1; } }"),
        new("AutoPropertyBecomesFullProperty", "public class Order { public int Count { get; set; } }", "public class Order { private int count; public int Count { get => this.count; set => this.count = value; } }"),
        new(
            "PrimaryConstructorBecomesExplicit",
            "public class Order(int number) { public int Number => number; }",
            "public class Order { private readonly int number; public Order(int number) { this.number = number; } public int Number => this.number; }"),
        new(
            "ExtensionMethodMovesIntoExtensionBlock",
            "public static class Numbers { public static int Twice(this int value) => value * 2; }",
            "public static class Numbers { extension(int value) { public int Twice() => value * 2; } }"),
        new("MembersAreReordered", "public class Order { public void Send() { } public void Cancel() { } }", "public class Order { public void Cancel() { } public void Send() { } }"),
        new("ClassIsSplitIntoParts", "public class Order { public void Send() { } public void Cancel() { } }", "public partial class Order { public void Send() { } } public partial class Order { public void Cancel() { } }"),
        new("AsyncIsAdded", "public class Order { public Task Send() => Task.CompletedTask; }", "public class Order { public async Task Send() { await Task.Yield(); } }"),
        new("IteratorIsUsed", "public class Order { public IEnumerable<int> Numbers() => new[] { 1 }; }", "public class Order { public IEnumerable<int> Numbers() { yield return 1; } }"),
        new("PrivateMemberIsAdded", "public class Order { }", "public class Order { private int count; private void Count() { this.count++; } }"),
        new("InternalMemberIsRemoved", "public class Order { internal void Send() { } }", "public class Order { }"),
        new("InternalTypeIsAdded", "public class Order;", "public class Order; internal class Line;"),
        new("PrivateProtectedMemberIsAdded", "public class Order { }", "public class Order { private protected void Send() { } }"),
        new("ProtectedMemberIsAddedToSealedClass", "public sealed class Order { }", "public sealed class Order { internal void Send() { } }"),
        new("TypeParameterOfMethodIsRenamed", "public class Box { public T Get<T>(T item) => item; }", "public class Box { public TItem Get<TItem>(TItem item) => item; }"),
        new("ExplicitInterfaceImplementationIsAdded", "public class Store : IDisposable { public void Dispose() { } }", "public class Store : IDisposable { public void Dispose() { } void IDisposable.Dispose() { } }"),
        new("StaticConstructorIsAdded", "public class Order { public static int Count; }", "public class Order { public static int Count; static Order() { Count = 1; } }"),
        new("FileLocalTypeIsAdded", "public class Order;", "public class Order; file class Helper;"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_PublicApiIsTheSame_Then_ThereShouldBeNoFindings(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().BeEmpty();
        result.FromAssemblies.Should().BeEmpty();
        result.FromChangeSet.Should().BeEmpty();
    }
}
