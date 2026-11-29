// --------------------------------------------------------------------------------------------------------------------
// <copyright file="AbstractionImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests that the impact of a change crosses abstractions: code that uses an interface member or a member that can be overridden
/// may run any implementation of it, so a change of an implementation impacts the code that uses the abstraction.
/// </summary>
public class AbstractionImpactFixture
{
    private const string Repositories = """
        public interface IRepository
        {
            void Save();

            int Count { get; }

            event EventHandler Saved;

            string Describe() => "repository";
        }

        public class SqlRepository : IRepository
        {
            public event EventHandler? Saved;

            public int Count
            {
                get { return 1; }
            }

            public void Save()
            {
                Console.WriteLine("sql");
                this.Saved?.Invoke(this, EventArgs.Empty);
            }
        }

        public class MemoryRepository : IRepository
        {
            public event EventHandler? Saved;

            public int Count => 0;

            public void Save()
            {
                Console.WriteLine("memory");
                this.Saved?.Invoke(this, EventArgs.Empty);
            }
        }

        public class Service
        {
            private readonly IRepository repository;

            public Service(IRepository repository)
            {
                this.repository = repository;
            }

            public void Store()
            {
                this.repository.Save();
            }

            public int Count()
            {
                return this.repository.Count;
            }

            public string Describe()
            {
                return this.repository.Describe();
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void StoresThroughInterface()
            {
                new Service(new MemoryRepository()).Store();
            }

            [EntryPoint]
            public void CountsThroughInterface()
            {
                new Service(new MemoryRepository()).Count();
            }

            [EntryPoint]
            public void DescribesThroughInterface()
            {
                new Service(new MemoryRepository()).Describe();
            }

            [EntryPoint]
            public void SavesToSql()
            {
                new SqlRepository().Save();
            }

            [EntryPoint]
            public void SavesToMemory()
            {
                new MemoryRepository().Save();
            }

            [EntryPoint]
            public void Other()
            {
                new MemoryRepository();
            }
        }
        """;

    [Test]
    public void Analyze_When_ImplementationChanged_Then_EntryPointsThatUseTheInterfaceShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Repositories, was: "Console.WriteLine(\"mssql\");", now: "Console.WriteLine(\"sql\");");

        result.GetAffected().Should().Equal("SqlRepository.Save()");
        result.GetImpacted().Should().Equal("Tests.SavesToSql", "Tests.StoresThroughInterface");
        result.ImpactedEntryPoints.Single(x => x.EntryPoint.Name == "Tests.StoresThroughInterface").Path.Select(x => (x.Symbol.Name, x.Cause)).Should().Equal(
            ("Tests.StoresThroughInterface()", ImpactCause._Reference),
            ("Service.Store()", ImpactCause._Reference),
            ("IRepository.Save()", ImpactCause._Implementation),
            ("SqlRepository.Save()", ImpactCause._Changed(SymbolChangeKind.Modified, TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName))));
    }

    [Test]
    [Arguments("get { return 2; }", "get { return 1; }", "Tests.CountsThroughInterface")]
    [Arguments("=> \"storage\";", "=> \"repository\";", "Tests.DescribesThroughInterface")]
    public void Analyze_When_ImplementedPropertyOrDefaultImplementationChanged_Then_EntryPointsThatUseTheInterfaceShouldBeImpacted(string was, string now, string expectedEntryPoint)
    {
        var result = TestCodeBase.Analyze(Repositories, was, now);

        result.GetImpacted().Should().Equal(expectedEntryPoint);
    }

    [Test]
    public void Analyze_When_ExplicitImplementationChanged_Then_EntryPointsThatUseTheInterfaceShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public interface IRunner
            {
                void Run();
            }

            public class Runner : IRunner
            {
                void IRunner.Run()
                {
                    Console.WriteLine("explicit");
                }

                public void Run()
                {
                    Console.WriteLine("implicit");
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void RunsThroughInterface()
                {
                    IRunner runner = new Runner();
                    runner.Run();
                }

                [EntryPoint]
                public void RunsThroughClass()
                {
                    new Runner().Run();
                }
            }
            """,
            was: "Console.WriteLine(\"other\");",
            now: "Console.WriteLine(\"explicit\");");

        result.GetAffected().Should().Equal("Runner.IRunner.Run()");
        result.GetImpacted().Should().Equal("Tests.RunsThroughInterface");
    }

    [Test]
    public void Analyze_When_OverrideChanged_Then_EntryPointsThatCallAnOverriddenMemberShouldBeImpacted()
    {
        // An assembly calls a member that can be overridden as the one that declares it first, whatever type it is called on.
        // So from the assemblies the call of another override is a call of any override.
        var result = TestCodeBase.Analyze(
            """
            public abstract class Shape
            {
                public abstract double Area();

                public double DoubleArea()
                {
                    return this.Area() * 2;
                }
            }

            public class Rectangle : Shape
            {
                public override double Area()
                {
                    return 2;
                }
            }

            public class Square : Rectangle
            {
                public override double Area()
                {
                    return 4;
                }
            }

            public class Circle : Shape
            {
                public override double Area()
                {
                    return 3;
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void CallsThroughBase() => new Circle().DoubleArea();

                [EntryPoint]
                public void CallsOverriddenMember() => new Rectangle().Area();

                [EntryPoint]
                public void CallsOverride() => new Square().Area();

                [EntryPoint]
                public void CallsOtherOverride() => new Circle().Area();

                [EntryPoint]
                public void Other() => new Circle();
            }
            """,
            was: "return 5;",
            now: "return 4;",
            new FromAssemblies("Tests.CallsOtherOverride", "Tests.CallsOverriddenMember", "Tests.CallsOverride", "Tests.CallsThroughBase"));

        result.GetAffected().Should().Equal("Square.Area()");
        result.GetImpacted().Should().Equal("Tests.CallsOverriddenMember", "Tests.CallsOverride", "Tests.CallsThroughBase");
        result.GetPath("Tests.CallsThroughBase").Should().Equal("Tests.CallsThroughBase()", "Shape.DoubleArea()", "Shape.Area()", "Rectangle.Area()", "Square.Area()");
    }

    [Test]
    public void Analyze_When_BaseClassMemberImplementsInterfaceForDerivedClass_Then_EntryPointsThatUseTheInterfaceShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public interface IGreeter
            {
                string Greet();
            }

            public class Person
            {
                public string Greet()
                {
                    return "Hello";
                }
            }

            public class Host : Person, IGreeter
            {
            }

            public class Tests
            {
                [EntryPoint]
                public void GreetsThroughInterface() => Welcome(new Host());

                [EntryPoint]
                public void Other() => new Host();

                private static string Welcome(IGreeter greeter)
                {
                    return greeter.Greet();
                }
            }
            """,
            was: "return \"Hi\";",
            now: "return \"Hello\";");

        result.GetImpacted().Should().Equal("Tests.GreetsThroughInterface");
        result.GetPath("Tests.GreetsThroughInterface").Should().Equal("Tests.GreetsThroughInterface()", "Tests.Welcome(IGreeter)", "IGreeter.Greet()", "Person.Greet()");
    }

    [Test]
    public void Analyze_When_ImplementationOfGenericInterfaceChanged_Then_EntryPointsThatUseTheInterfaceShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public interface IHandler<TMessage>
            {
                void Handle(TMessage message);
            }

            public class TextHandler : IHandler<string>
            {
                public void Handle(string message)
                {
                    Console.WriteLine(message);
                }
            }

            public class Dispatcher<TMessage>
            {
                private readonly IHandler<TMessage> handler;

                public Dispatcher(IHandler<TMessage> handler)
                {
                    this.handler = handler;
                }

                public void Dispatch(TMessage message)
                {
                    this.handler.Handle(message);
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void Dispatches() => new Dispatcher<string>(new TextHandler()).Dispatch("text");

                [EntryPoint]
                public void Other() => new TextHandler();
            }
            """,
            was: "Console.Write(message);",
            now: "Console.WriteLine(message);");

        result.GetImpacted().Should().Equal("Tests.Dispatches");
    }

    [Test]
    [Arguments("Console.WriteLine(\"done\");", "Console.WriteLine(\"disposed\");", "Resource.Dispose()", new[] { "Tests.CreatesResource", "Tests.Disposes" })]
    [Arguments("return \"cash\";", "return \"money\";", "Money.ToString()", new[] { "Tests.Formats", "Tests.TakesMoney" })]
    public void Analyze_When_ImplementationOfMemberDeclaredOutsideOfTheCodeBaseChanged_Then_EntryPointsThatUseItsTypeShouldBeImpacted(
        string was,
        string now,
        string expectedAffectedSymbol,
        string[] expectedEntryPoints)
    {
        var result = TestCodeBase.Analyze(
            """
            public class Resource : IDisposable
            {
                public void Dispose()
                {
                    Console.WriteLine("disposed");
                }
            }

            public class Money
            {
                public override string ToString()
                {
                    return "money";
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void Disposes()
                {
                    using var resource = new Resource();
                }

                [EntryPoint]
                public void CreatesResource()
                {
                    // Whatever the resource is passed to may dispose it.
                    GC.KeepAlive(new Resource());
                }

                [EntryPoint]
                public void Formats()
                {
                    Console.WriteLine(new Money());
                }

                [EntryPoint]
                public void TakesMoney()
                {
                    Print(null);
                }

                [EntryPoint]
                public void Other()
                {
                    Console.WriteLine("other");
                }

                private static void Print(Money? money)
                {
                    Console.WriteLine(money);
                }
            }
            """,
            was,
            now);

        result.GetAffected().Should().Equal(expectedAffectedSymbol);
        result.GetImpacted().Should().Equal(expectedEntryPoints);
    }

    [Test]
    public void Analyze_When_ImplementationOfMemberDeclaredOutsideOfTheCodeBaseChanged_Then_PathShouldLeadThroughItsType()
    {
        var result = TestCodeBase.Analyze(
            """
            public class Money
            {
                public override string ToString()
                {
                    return "money";
                }
            }

            public class Tests
            {
                [EntryPoint]
                public void Formats()
                {
                    Console.WriteLine(new Money());
                }
            }
            """,
            was: "return \"cash\";",
            now: "return \"money\";");

        result.ImpactedEntryPoints.Single().Path.Select(x => (x.Symbol.Name, x.Symbol.Kind, x.Cause)).Should().Equal(
            ("Tests.Formats()", CodeSymbolKind.Method, ImpactCause._Reference),
            ("Money", CodeSymbolKind.Type, ImpactCause._Member),
            ("Money.ToString()", CodeSymbolKind.Method, ImpactCause._Changed(SymbolChangeKind.Modified, TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName))));
    }

    [Test]
    public void Analyze_When_OverrideWasRemoved_Then_EntryPointsThatCallTheOverriddenMemberShouldBeImpacted()
    {
        var testee = TestCodeBase.Create("""
            public class Shape
            {
                public virtual string Describe() => "shape";
            }

            public class Circle : Shape
            {
            }

            public class Tests
            {
                [EntryPoint]
                public void DescribesShape() => Describe(new Circle());

                [EntryPoint]
                public void Other() => Console.WriteLine("other");

                private static string Describe(Shape shape)
                {
                    return shape.Describe();
                }
            }
            """);

        var result = testee.Analyze(testee.Modified(
            TestCodeBase.AppName,
            TestCodeBase.AppFileName,
            was: "public class Circle : Shape\r\n{ public override string Describe() => \"circle\";",
            now: "public class Circle : Shape\r\n{"));

        result.GetImpacted().Should().Equal("Tests.DescribesShape");
    }

    [Test]
    public void Analyze_When_InterfaceDeclarationChanged_Then_EntryPointsThatUseItsImplementationsShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public partial interface IShape
            {
                double Area();
            }

            public class Circle : IShape
            {
                public double Area() => 3;
            }

            public class Label
            {
                public string Text => "label";
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesImplementation() => new Circle().Area();

                [EntryPoint]
                public void Other() => _ = new Label().Text;
            }
            """,
            was: "public interface IShape",
            now: "public partial interface IShape");

        result.GetAffected().Should().Equal("IShape");
        result.GetImpacted().Should().Equal("Tests.UsesImplementation");
        result.GetPath("Tests.UsesImplementation").Should().Equal("Tests.UsesImplementation()", "Circle", "IShape");
    }
}
