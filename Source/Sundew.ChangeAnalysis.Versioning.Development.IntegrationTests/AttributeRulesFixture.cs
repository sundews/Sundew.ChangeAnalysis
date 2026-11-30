// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AttributeRulesFixture.cs" company="Sundews">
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
/// Tests the rules for changes of attributes: MA14, MA46 to MA50, MI17 to MI20 and PA06.
/// </summary>
public class AttributeRulesFixture
{
    private const string Mark = "[AttributeUsage(AttributeTargets.All, AllowMultiple = true)] public sealed class MarkAttribute(string name = \"\") : Attribute { public string Name => name; } ";
    private const string Send = "public class Order { public void Send() { } }";

    private static readonly ApiCase[] Cases =
    [
        new("FlagsIsAdded", "public enum Options { None, Fast }", "[Flags] public enum Options { None, Fast }", "MA14 T:Options"),
        new("FlagsIsRemoved", "[Flags] public enum Options { None, Fast }", "public enum Options { None, Fast }", "MA14 T:Options"),
        new("ObsoleteIsAddedAsError", Send, "public class Order { [Obsolete(\"Use Ship\", true)] public void Send() { } }", "MA46 M:Order.Send"),
        new("ObsoleteBecomesError", "public class Order { [Obsolete(\"Use Ship\")] public void Send() { } }", "public class Order { [Obsolete(\"Use Ship\", true)] public void Send() { } }", "MA46 M:Order.Send"),
        new("ExperimentalIsAdded", Send, "public class Order { [Experimental(\"SHOP001\")] public void Send() { } }", "MA46 M:Order.Send"),
        new("RequiresUnreferencedCodeIsAdded", Send, "public class Order { [RequiresUnreferencedCode(\"Uses reflection\")] public void Send() { } }", "MA47 M:Order.Send"),
        new("UnsupportedPlatformIsAdded", Send, "public class Order { [UnsupportedOSPlatform(\"browser\")] public void Send() { } }", "MA47 M:Order.Send"),
        new("FirstSupportedPlatformIsAdded", Send, "public class Order { [SupportedOSPlatform(\"windows\")] public void Send() { } }", "MA47 M:Order.Send"),
        new(
            "SupportedPlatformIsRemoved",
            "public class Order { [SupportedOSPlatform(\"windows\")] [SupportedOSPlatform(\"linux\")] public void Send() { } }",
            "public class Order { [SupportedOSPlatform(\"windows\")] public void Send() { } }",
            "MA47 M:Order.Send"),
        new(
            "AttributeCanBeUsedOnFewerTargets",
            "[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)] public sealed class NoteAttribute : Attribute;",
            "[AttributeUsage(AttributeTargets.Class)] public sealed class NoteAttribute : Attribute;",
            "MA48 T:NoteAttribute"),
        new(
            "AttributeCanNoLongerBeUsedMoreThanOnce",
            "[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)] public sealed class NoteAttribute : Attribute;",
            "[AttributeUsage(AttributeTargets.Class)] public sealed class NoteAttribute : Attribute;",
            "MA48 T:NoteAttribute"),
        new(
            "CallerMemberNameIsRemoved",
            "public class Order { public void Log([CallerMemberName] string caller = \"\") { } }",
            "public class Order { public void Log(string caller = \"\") { } }",
            "MA48 M:Order.Log(System.String)[caller]"),
        new(
            "SetsRequiredMembersIsRemoved",
            "public class Order { [SetsRequiredMembers] public Order() { this.Name = string.Empty; } public required string Name { get; set; } }",
            "public class Order { public Order() { this.Name = string.Empty; } public required string Name { get; set; } }",
            "MA48 M:Order.#ctor"),
        new("SerializableIsRemoved", "[Serializable] public class Order;", "public class Order;", "MA49 T:Order"),
        new(
            "ArgumentOfDataMemberChanges",
            "public class Order { [System.Runtime.Serialization.DataMember(Name = \"name\")] public string Name { get; set; } = string.Empty; }",
            "public class Order { [System.Runtime.Serialization.DataMember(Name = \"title\")] public string Name { get; set; } = string.Empty; }",
            "MA49 P:Order.Name"),
        new(
            "JsonPropertyNameIsRemoved",
            "public class Order { [System.Text.Json.Serialization.JsonPropertyName(\"name\")] public string Name { get; set; } = string.Empty; }",
            "public class Order { public string Name { get; set; } = string.Empty; }",
            "MA49 P:Order.Name"),
        new("PackingOfStructChanges", "public struct Point { public int X; public int Y; }", "[StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Point { public int X; public int Y; }", "MA50 T:Point"),
        new("LayoutKindOfStructChanges", "public struct Point { public int X; public int Y; }", "[StructLayout(LayoutKind.Auto)] public struct Point { public int X; public int Y; }", "MA50 T:Point"),
        new("LayoutIsWrittenAsTheDefault", "public struct Point { public int X; public int Y; }", "[StructLayout(LayoutKind.Sequential)] public struct Point { public int X; public int Y; }"),
        new(
            "OffsetOfFieldChanges",
            "[StructLayout(LayoutKind.Explicit)] public struct Overlay { [FieldOffset(0)] public int Low; [FieldOffset(4)] public int High; }",
            "[StructLayout(LayoutKind.Explicit)] public struct Overlay { [FieldOffset(0)] public int Low; [FieldOffset(8)] public int High; }",
            "MA50 F:Overlay.High"),
        new("LengthOfInlineArrayChanges", "[InlineArray(4)] public struct Buffer { private int first; }", "[InlineArray(8)] public struct Buffer { private int first; }", "MA50 T:Buffer"),
        new("ObsoleteIsAddedAsWarning", Send, "public class Order { [Obsolete(\"Use Ship\")] public void Send() { } }", "MI17 M:Order.Send"),
        new("ExperimentalIsRemoved", "public class Order { [Experimental(\"SHOP001\")] public void Send() { } }", Send, "MI18 M:Order.Send"),
        new(
            "MemberOfExperimentalTypeIsRemoved",
            "[Experimental(\"SHOP001\")] public class Order { public void Send() { } public void Cancel() { } }",
            "[Experimental(\"SHOP001\")] public class Order { public void Send() { } }",
            "MI18 M:Order.Cancel"),
        new("ExperimentalTypeIsRemoved", "[Experimental(\"SHOP001\")] public class Order; public class Line;", "public class Line;", "MI18 T:Order"),
        new(
            "ParameterOfExperimentalMemberChanges",
            "public class Order { [Experimental(\"SHOP001\")] public void Send(int priority) { } }",
            "public class Order { [Experimental(\"SHOP001\")] public void Send(long priority) { } }",
            "MI18 M:Order.Send(System.Int64)"),
        new(
            "CallerMemberNameIsAdded",
            "public class Order { public void Log(string caller = \"\") { } }",
            "public class Order { public void Log([CallerMemberName] string caller = \"\") { } }",
            "MI19 M:Order.Log(System.String)[caller]"),
        new(
            "AttributeCanBeUsedOnMoreTargets",
            "[AttributeUsage(AttributeTargets.Class)] public sealed class NoteAttribute : Attribute;",
            "[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)] public sealed class NoteAttribute : Attribute;",
            "MI19 T:NoteAttribute"),
        new("AttributeUsageIsRemoved", "[AttributeUsage(AttributeTargets.Class)] public sealed class NoteAttribute : Attribute;", "public sealed class NoteAttribute : Attribute;", "MI19 T:NoteAttribute"),
        new(
            "SupportedPlatformIsAdded",
            "public class Order { [SupportedOSPlatform(\"windows\")] public void Send() { } }",
            "public class Order { [SupportedOSPlatform(\"windows\")] [SupportedOSPlatform(\"linux\")] public void Send() { } }",
            "MI19 M:Order.Send"),
        new("UnsupportedPlatformIsRemoved", "public class Order { [UnsupportedOSPlatform(\"browser\")] public void Send() { } }", Send, "MI19 M:Order.Send"),
        new("AttributeIsAdded", Mark + "public class Order;", Mark + "[Mark] public class Order;", "MI20 T:Order"),
        new("AttributeIsRemoved", Mark + "[Mark] public class Order;", Mark + "public class Order;", "MI20 T:Order"),
        new("ArgumentOfAttributeChanges", Mark + "[Mark(\"a\")] public class Order;", Mark + "[Mark(\"b\")] public class Order;", "MI20 T:Order"),
        new("OneOfTwoAttributesIsRemoved", Mark + "[Mark(\"a\")] [Mark(\"b\")] public class Order;", Mark + "[Mark(\"b\")] public class Order;", "MI20 T:Order"),
        new("AttributeIsAddedToReturnValue", Mark + "public class Order { public int Total() => 0; }", Mark + "public class Order { [return: Mark] public int Total() => 0; }", "MI20 M:Order.Total"),
        new("AttributeIsAddedToParameter", Mark + "public class Order { public void Send(int priority) { } }", Mark + "public class Order { public void Send([Mark] int priority) { } }", "MI20 M:Order.Send(System.Int32)[priority]"),
        new(
            "TypeArgumentOfAttributeChanges",
            "public sealed class UsesAttribute(Type type) : Attribute { public Type Type => type; } [Uses(typeof(List<int>))] public class Order;",
            "public sealed class UsesAttribute(Type type) : Attribute { public Type Type => type; } [Uses(typeof(List<long>))] public class Order;",
            "MI20 T:Order"),
        new("SerializableIsAdded", "public class Order;", "[Serializable] public class Order;", "MI20 T:Order"),
        new("ObsoleteIsRemoved", "public class Order { [Obsolete(\"Use Ship\")] public void Send() { } }", Send, "MI20 M:Order.Send"),
        new("MessageOfObsoleteChanges", "public class Order { [Obsolete(\"Use Ship\")] public void Send() { } }", "public class Order { [Obsolete(\"Use Deliver\")] public void Send() { } }", "MI20 M:Order.Send"),
        new(
            "JsonPropertyNameIsAdded",
            "public class Order { public string Name { get; set; } = string.Empty; }",
            "public class Order { [System.Text.Json.Serialization.JsonPropertyName(\"name\")] public string Name { get; set; } = string.Empty; }",
            "MI20 P:Order.Name"),
        new("AttributeUsageOnlyChangesWhetherItIsInherited", "[AttributeUsage(AttributeTargets.Class)] public class NoteAttribute : Attribute;", "[AttributeUsage(AttributeTargets.Class, Inherited = false)] public class NoteAttribute : Attribute;", "MI20 T:NoteAttribute"),
        new("AttributeOfInternalClassIsAdded", "internal sealed class NoteAttribute : Attribute; public class Order;", "internal sealed class NoteAttribute : Attribute; [Note] public class Order;"),
        new(
            "AttributeThatIsLeftOutOfTheAssemblyIsAdded",
            "[Conditional(\"TRACING\")] public sealed class NoteAttribute : Attribute; public class Order;",
            "[Conditional(\"TRACING\")] public sealed class NoteAttribute : Attribute; [Note] public class Order;"),
        new("DebuggerDisplayIsAdded", "public class Order;", "[DebuggerDisplay(\"Order\")] public class Order;", "PA06 T:Order"),
        new("EditorBrowsableIsRemoved", "public class Order { [EditorBrowsable(EditorBrowsableState.Never)] public void Send() { } }", Send, "PA06 M:Order.Send"),
        new("MethodImplIsAdded", Send, "public class Order { [MethodImpl(MethodImplOptions.NoInlining)] public void Send() { } }", "PA06 M:Order.Send"),
        new("SuppressMessageIsAdded", Send, "public class Order { [SuppressMessage(\"Design\", \"CA1000\")] public void Send() { } }"),
    ];

    public static IEnumerable<Func<ApiCase>> GetCases()
    {
        return Cases.Select(x => new Func<ApiCase>(() => x));
    }

    [Test]
    [MethodDataSource(nameof(GetCases))]
    public void Compare_When_AttributeChanges_Then_FindingsOfSourcesAndOfAssembliesShouldBeTheExpectedOnes(ApiCase apiCase)
    {
        var result = TestApi.Compare(apiCase);

        result.FromSources.Should().Equal(apiCase.Expected);
        result.FromAssemblies.Should().Equal(apiCase.FromAssemblies ?? apiCase.Expected);
        result.FromChangeSet.Should().Equal(apiCase.Expected);
    }
}
