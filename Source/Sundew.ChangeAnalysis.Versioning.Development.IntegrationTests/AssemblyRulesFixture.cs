// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AssemblyRulesFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;

/// <summary>
/// Tests the rules for changes of what identifies an assembly, MA02 and MA03, and the types that an assembly forwards to another one.
/// </summary>
public class AssemblyRulesFixture
{
    private const string CoreName = "Core";
    private const string Order = "public class Order { public void Send() { } } ";
    private const string Line = "public class Line;";
    private const string ForwardOrder = "[assembly: TypeForwardedTo(typeof(Order))] ";

    // The public key that the standard reserves for the assemblies of the framework, which is valid without a key pair to sign with.
    private static readonly ImmutableArray<byte> PublicKey = [0, 0, 0, 0, 0, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0];

    [Test]
    public void Compare_When_AssemblyHasAnotherName_Then_AssemblyShouldBeRenamed()
    {
        var baseCompilation = TestApi.Compile(Order);
        var compilation = TestApi.Compile(Order, "Other");

        var result = TestApi.Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly));
        var assemblyResult = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation))));

        result.Should().Equal("MA02 A:Other");
        assemblyResult.Should().Equal(result);
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public void Compare_When_StrongNameIsAddedOrRemoved_Then_StrongNameShouldBeChanged(bool hadStrongName, bool hasStrongName)
    {
        var baseCompilation = hadStrongName ? TestApi.CompileWithStrongName(Order, PublicKey) : TestApi.Compile(Order);
        var compilation = hasStrongName ? TestApi.CompileWithStrongName(Order, PublicKey) : TestApi.Compile(Order);

        var result = TestApi.Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly));
        var assemblyResult = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation))));

        result.Should().Equal("MA03 A:Library");
        assemblyResult.Should().Equal(result);
    }

    [Test]
    public void Compare_When_StrongNameIsTheSame_Then_ThereShouldBeNoFindings()
    {
        var baseCompilation = TestApi.CompileWithStrongName(Order, PublicKey);
        var compilation = TestApi.CompileWithStrongName(Order, PublicKey);

        var result = ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation)));

        result.Findings.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_TypeMovesToAnotherAssemblyAndIsForwarded_Then_ThereShouldBeNoFindings()
    {
        var core = TestApi.Compile(Order, CoreName);
        var baseCompilation = TestApi.Compile(Order + Line);
        var compilation = TestApi.Compile(ForwardOrder + Line, TestApi.AssemblyName, core.ToMetadataReference());

        var result = ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly);
        var assemblyResult = ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation), MetadataReference.CreateFromImage(TestApi.Emit(core))));

        result.Findings.Should().BeEmpty();
        assemblyResult.Findings.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_TypeThatIsForwardedLostMember_Then_MemberShouldBeRemoved()
    {
        var core = TestApi.Compile("public class Order { }", CoreName);
        var baseCompilation = TestApi.Compile(Order + Line);
        var compilation = TestApi.Compile(ForwardOrder + Line, TestApi.AssemblyName, core.ToMetadataReference());

        var result = TestApi.Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly));
        var assemblyResult = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation), MetadataReference.CreateFromImage(TestApi.Emit(core)))));

        result.Should().Equal("MA18 M:Order.Send");
        assemblyResult.Should().Equal(result);
    }

    [Test]
    public void Compare_When_AssemblyOfForwardedTypeIsNotAmongTheReferences_Then_NothingShouldBeSaidAboutTheType()
    {
        var core = TestApi.Compile(Order, CoreName);
        var baseCompilation = TestApi.Compile(Order + Line);
        var compilation = TestApi.Compile(ForwardOrder + Line, TestApi.AssemblyName, core.ToMetadataReference());

        var result = ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation)));

        result.Findings.Should().BeEmpty();
    }

    [Test]
    public void Compare_When_AssemblyStartsToForwardType_Then_TypeShouldBeAdded()
    {
        var core = TestApi.Compile(Order, CoreName);
        var baseCompilation = TestApi.Compile(Line);
        var compilation = TestApi.Compile(ForwardOrder + Line, TestApi.AssemblyName, core.ToMetadataReference());

        var result = TestApi.Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly));
        var assemblyResult = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation)), TestApi.Load(TestApi.Emit(compilation), MetadataReference.CreateFromImage(TestApi.Emit(core)))));

        result.Should().Equal("MI03 T:Order");
        assemblyResult.Should().Equal(result);
    }

    [Test]
    public void Compare_When_AssemblyStopsForwardingType_Then_TypeShouldBeRemoved()
    {
        var core = TestApi.Compile(Order, CoreName);
        var baseCompilation = TestApi.Compile(ForwardOrder + Line, TestApi.AssemblyName, core.ToMetadataReference());
        var compilation = TestApi.Compile(Line);

        var result = TestApi.Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly));
        var assemblyResult = TestApi.Format(ApiComparer.Compare(TestApi.Load(TestApi.Emit(baseCompilation), MetadataReference.CreateFromImage(TestApi.Emit(core))), TestApi.Load(TestApi.Emit(compilation))));

        result.Should().Equal("MA05 T:Order");
        assemblyResult.Should().Equal(result);
    }
}
