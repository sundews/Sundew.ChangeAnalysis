// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProjectIndexFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System;
using System.Linq;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.Declarations;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// Tests what the index of a project contains, when it is made from the compilation of the project.
/// </summary>
public class ProjectIndexFixture
{
    private const string Source = """
        namespace Shop;

        public interface IGreeter
        {
            string Greet(string name);
        }

        public class Greeter : IGreeter
        {
            private readonly string greeting = "Hello";

            public string Greet(string name)
            {
                return this.greeting + " " + name;
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void Greets()
            {
                new Greeter().Greet("you");
            }
        }
        """;

    [Test]
    public void Create_Then_IndexShouldDescribeTheProject()
    {
        var result = CreateIndex();

        result.AssemblyName.Should().Be(TestCodeBase.AppName);
        result.ProjectFilePath.Should().Be(TestCodeBase.GetProjectFilePath(TestCodeBase.AppName));
        result.LanguageVersion.Should().Be("preview");
        result.ReferencedAssemblies.Should().BeEmpty();
        result.Symbols.Select(x => x.Id.Id).Should().BeInAscendingOrder(StringComparer.Ordinal);
        result.Symbols.Where(x => x.IsDeclared).Select(x => x.Name).Should().Contain(["App", "Shop.IGreeter", "Shop.IGreeter.Greet(string)", "Shop.Greeter", "Shop.Greeter.greeting", "Shop.Greeter.Greet(string)", "Shop.Tests.Greets()"]);
        result.EntryPoints.Select(x => (x.Kind, x.Name, x.Declaration?.Name)).Should().Equal(("Test", "Tests.Greets", "Shop.Tests.Greets()"));
    }

    [Test]
    public void Create_Then_IndexShouldHaveTheDeclarationsOfEachFileWithTheirSymbols()
    {
        var index = CreateIndex();

        var result = index.Files.Single(x => x.Path == TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName));

        result.Declarations.Select(x => (x.Key, x.Kind, index.Symbols[x.Symbol].Name)).Should().Equal(
            ("N:Shop|T:IGreeter", DeclarationKind.Type, "Shop.IGreeter"),
            ("N:Shop|T:IGreeter|M:Greet(string)", DeclarationKind.Method, "Shop.IGreeter.Greet(string)"),
            ("N:Shop|T:Greeter", DeclarationKind.Type, "Shop.Greeter"),
            ("N:Shop|T:Greeter|F:greeting", DeclarationKind.Field, "Shop.Greeter.greeting"),
            ("N:Shop|T:Greeter|M:Greet(string)", DeclarationKind.Method, "Shop.Greeter.Greet(string)"),
            ("N:Shop|T:Tests", DeclarationKind.Type, "Shop.Tests"),
            ("N:Shop|T:Tests|M:Greets()", DeclarationKind.Method, "Shop.Tests.Greets()"));
        result.Declarations.Select(x => x.Container).Should().Equal(ProjectIndex.None, 0, ProjectIndex.None, 2, 2, ProjectIndex.None, 5);
    }

    [Test]
    public void Create_Then_IndexShouldHaveTheDependenciesOfTheDeclaredSymbols()
    {
        var index = CreateIndex();

        var result = index.Dependencies.Select(x => (index.Symbols[x.Dependent].Name, index.Symbols[x.DependsOn].Name, x.Kind)).ToArray();

        result.Should().Contain(("Shop.Tests.Greets()", "Shop.Greeter.Greet(string)", DependencyKind.Reference));
        result.Should().Contain(("Shop.Greeter.Greet(string)", "Shop.Greeter.greeting", DependencyKind.Reference));
        result.Should().Contain(("Shop.IGreeter.Greet(string)", "Shop.Greeter.Greet(string)", DependencyKind.Implementation));
        result.Should().Contain(("Shop.Greeter", "Shop.Greeter.greeting", DependencyKind.Member));
    }

    [Test]
    public void Create_Then_EntryPointShouldBeDescribedByItsDeclaration()
    {
        var result = CreateIndex();

        result.EntryPoints.Should().ContainSingle().Which.Declaration.Should().Be(new CodeSymbol(new SymbolId("App", "M:Shop.Tests.Greets"), "Shop.Tests.Greets()", CodeSymbolKind.Method));
    }

    private static ProjectIndex CreateIndex()
    {
        return ProjectIndexer.Create(TestCodeBase.Create(Source).CodeBase.Projects[0], [new TestEntryPointProvider()], [TestCodeBase.AppName]);
    }
}
