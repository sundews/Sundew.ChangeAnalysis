// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TypeImpactFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Development.IntegrationTests;

using System.Linq;
using AwesomeAssertions;

/// <summary>
/// Tests the impact of changes that concern a type as a whole: its declaration, and the members that run for whatever uses the type,
/// such as constructors and initializers.
/// </summary>
public class TypeImpactFixture
{
    private const string Services = """
        public class Service
        {
            public Service()
            {
                Console.WriteLine("created");
            }

            public void Run()
            {
            }
        }

        public class SpecialService : Service
        {
        }

        public class Holder
        {
            private readonly Service service = new Service();

            public void Use()
            {
                this.service.Run();
            }
        }

        public class Owner
        {
            public Service Service { get; } = new();

            public int Count => 1;
        }

        public static class Factory
        {
            public static object Create()
            {
                return new SpecialService();
            }
        }

        public class Tests
        {
            [EntryPoint]
            public void Creates() => new Service();

            [EntryPoint]
            public void CreatesTargetTyped()
            {
                Service service = new();
            }

            [EntryPoint]
            public void CreatesDerived() => new SpecialService();

            [EntryPoint]
            public void CreatesThroughFactory() => Factory.Create();

            [EntryPoint]
            public void UsesHolder() => new Holder().Use();

            [EntryPoint]
            public void UsesOwner() => _ = new Owner().Count;

            [EntryPoint]
            public void TakesService() => Take(null);

            [EntryPoint]
            public void Other() => Console.WriteLine("other");

            private static void Take(Service? service)
            {
            }
        }
        """;

    [Test]
    public void Analyze_When_ConstructorChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Services, was: "Console.WriteLine(\"new\");", now: "Console.WriteLine(\"created\");");

        result.GetAffected().Should().Equal("Service.Service()");
        result.GetImpacted().Should().Equal(
            "Tests.Creates",
            "Tests.CreatesDerived",
            "Tests.CreatesTargetTyped",
            "Tests.CreatesThroughFactory",
            "Tests.TakesService",
            "Tests.UsesHolder",
            "Tests.UsesOwner");
        result.GetPath("Tests.Creates").Should().Equal("Tests.Creates()", "Service.Service()");
        result.GetPath("Tests.CreatesDerived").Should().Equal("Tests.CreatesDerived()", "SpecialService", "Service", "Service.Service()");
    }

    [Test]
    public void Analyze_When_TypeDeclarationChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(Services, was: "public sealed class SpecialService", now: "public class SpecialService");

        result.GetAffected().Should().Equal("SpecialService");
        result.GetImpacted().Should().Equal("Tests.CreatesDerived", "Tests.CreatesThroughFactory");
    }

    [Test]
    public void Analyze_When_WhatAnInstanceInitializerUsesChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public static class Defaults
            {
                public static int Size() => 10;
            }

            public class Buffer
            {
                private readonly int size = Defaults.Size();

                public int Capacity { get; } = Defaults.Size() * 2;

                public int Length => 0;
            }

            public static class Settings
            {
                public static readonly int Size = Defaults.Size();

                public static int Other => 1;
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesInstance() => _ = new Buffer().Length;

                [EntryPoint]
                public void UsesStaticField() => _ = Settings.Size;

                [EntryPoint]
                public void UsesOtherStaticMember() => _ = Settings.Other;
            }
            """,
            was: "=> 20;",
            now: "=> 10;");

        result.GetImpacted().Should().Equal("Tests.UsesInstance", "Tests.UsesStaticField");
        result.GetPath("Tests.UsesInstance").Should().Equal("Tests.UsesInstance()", "Buffer", "Buffer.size", "Defaults.Size()");
    }

    [Test]
    [Arguments("size = 1;", "size = 2;")]
    [Arguments("= 3;", "= 4;")]
    public void Analyze_When_InstanceInitializerChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted(string was, string now)
    {
        var result = TestCodeBase.Analyze(
            """
            public class Buffer
            {
                private readonly int size = 2;

                public int Capacity { get; } = 4;

                public int Length => 0;
            }

            public static class Settings
            {
                public static readonly int Size = 6;
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesInstance() => _ = new Buffer().Length;

                [EntryPoint]
                public void UsesStaticField() => _ = Settings.Size;
            }
            """,
            was,
            now);

        result.GetImpacted().Should().Equal("Tests.UsesInstance");
    }

    [Test]
    public void Analyze_When_WhatAStaticConstructorUsesChanged_Then_EntryPointsThatUseTheTypeShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public static class Defaults
            {
                public static int Size() => 10;
            }

            public static class Registry
            {
                static Registry()
                {
                    Size = Defaults.Size();
                }

                public static int Size { get; }

                public static int Other => 1;
            }

            public class Tests
            {
                [EntryPoint]
                public void UsesRegistry() => _ = Registry.Other;

                [EntryPoint]
                public void Other() => Console.WriteLine("other");
            }
            """,
            was: "=> 20;",
            now: "=> 10;");

        result.GetImpacted().Should().Equal("Tests.UsesRegistry");
        result.GetPath("Tests.UsesRegistry").Should().Equal("Tests.UsesRegistry()", "Registry", "Registry.Registry()", "Defaults.Size()");
    }

    [Test]
    public void Analyze_When_RecordDeclarationChanged_Then_EntryPointsThatUseTheRecordShouldBeImpacted()
    {
        var result = TestCodeBase.Analyze(
            """
            public record Point(int X, int Y);

            public record Size(int Width);

            public class Tests
            {
                [EntryPoint]
                public void Creates() => new Point(1, 2);

                [EntryPoint]
                public void Reads() => _ = Origin().X;

                [EntryPoint]
                public void Compares() => _ = Origin() == Origin();

                [EntryPoint]
                public void Other() => new Size(1);

                private static Point Origin()
                {
                    return new Point(0, 0);
                }
            }
            """,
            was: "record Point(int X, long Y);",
            now: "record Point(int X, int Y);");

        result.GetAffected().Should().Equal("Point");
        result.GetImpacted().Should().Equal("Tests.Compares", "Tests.Creates", "Tests.Reads");
    }

    [Test]
    public void Analyze_When_PartOfATypeInAnotherFileChanged_Then_EntryPointsThatUseTheChangedMemberShouldBeImpacted()
    {
        var testee = new TestCodeBase().AddProject(
            TestCodeBase.AppName,
            ("Shape.cs", "public partial class Shape { public int Sides() { return 4; } }"),
            ("Shape.Area.cs", "public partial class Shape { public int Area() { return 16; } }"),
            ("Tests.cs", "public class Tests { [EntryPoint] public void Sides() { new Shape().Sides(); } [EntryPoint] public void Area() { new Shape().Area(); } }"));

        var result = testee.Analyze(testee.Modified(TestCodeBase.AppName, "Shape.Area.cs", was: "return 8;", now: "return 16;"));

        result.GetImpacted().Should().Equal("Tests.Area");
    }

    [Test]
    public void Analyze_When_ConstructorOfTypeThatDeclaresEntryPointsChanged_Then_EntryPointsThatDependOnTheirTypeShouldBeImpacted()
    {
        const string source = """
            public class Tests
            {
                private readonly int seed;

                public Tests()
                {
                    this.seed = 1;
                }

                [EntryPoint]
                public void First()
                {
                }

                [EntryPoint]
                public void Second()
                {
                }
            }

            public class OtherTests
            {
                [EntryPoint]
                public void Third()
                {
                }
            }
            """;
        var testee = TestCodeBase.Create(source);
        var fileChange = testee.Modified(TestCodeBase.AppName, TestCodeBase.AppFileName, was: "this.seed = 2;", now: "this.seed = 1;");

        var result = testee.AnalyzeWithTypeDependency(fileChange);
        var resultWithoutDependency = testee.Analyze(fileChange);

        result.GetImpacted().Should().Equal("Tests.First", "Tests.Second");
        result.ImpactedEntryPoints[0].Path.Select(x => (x.Symbol.Name, x.Cause)).Should().Equal(
            ("Tests.First()", ImpactCause._Dependency),
            ("Tests", ImpactCause._Member),
            ("Tests.Tests()", ImpactCause._Changed(SymbolChangeKind.Modified, TestCodeBase.GetPath(TestCodeBase.AppName, TestCodeBase.AppFileName))));
        resultWithoutDependency.GetImpacted().Should().BeEmpty();
    }

    [Test]
    public void Analyze_When_ModuleInitializerChanged_Then_EntryPointsOfTheProjectAndOfProjectsThatReferenceItShouldBeImpacted()
    {
        var testee = new TestCodeBase()
            .AddProject(
                "Core",
                ("Startup.cs", "public static class Startup { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Initialize() { Console.WriteLine(\"loaded\"); } }"),
                ("CoreTests.cs", "public class CoreTests { [EntryPoint] public void First() { } }"))
            .AddProject("App.Tests", ["Core"], ("AppTests.cs", "public class AppTests { [EntryPoint] public void Second() { } }"))
            .AddProject("Other.Tests", ("OtherTests.cs", "public class OtherTests { [EntryPoint] public void Third() { } }"));

        var result = testee.Analyze(testee.Modified("Core", "Startup.cs", was: "\"loading\"", now: "\"loaded\""));

        result.GetImpacted().Should().Equal("AppTests.Second", "CoreTests.First");
        result.GetPath("AppTests.Second").Should().Equal("AppTests.Second()", "App.Tests", "Core", "Startup.Initialize()");
    }

    [Test]
    public void Analyze_When_ProjectIsBuiltForSeveralTargetFrameworks_Then_EntryPointsShouldBeReportedOnce()
    {
        const string library = "public static class Clock { public static int Hour() { return 12; } }";
        const string tests = "public class ClockTests { [EntryPoint] public void ReadsHour() { Clock.Hour(); } }";
        var testee = new TestCodeBase()
            .AddProject("Core", ("Clock.cs", library))
            .AddProject("Core.Tests", ["Core"], ("ClockTests.cs", tests))
            .AddProject("Core", ("Clock.cs", library))
            .AddProject("Core.Tests", ["Core"], ("ClockTests.cs", tests));

        var result = testee.Analyze(testee.Modified("Core", "Clock.cs", was: "return 11;", now: "return 12;"));

        result.GetAffected().Should().Equal("Clock.Hour()");
        result.GetImpacted().Should().Equal("ClockTests.ReadsHour");
        result.EntryPoints.Select(x => x.Name).Should().Equal("ClockTests.ReadsHour");
    }
}
