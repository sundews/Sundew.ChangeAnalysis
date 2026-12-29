// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PredictionApiFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// Tests that the prediction compares the public API before the build: MSBuild gives the compiler arguments of the restored projects, which are compiled in memory and compared with the packages of the release.
/// </summary>
[ParallelLimiter<DotnetParallelLimit>]
public class PredictionApiFixture
{
    private const string GeneratorProjectPath = "src/Shop.Generators/Shop.Generators.csproj";
    private const string GeneratorReference = "<ProjectReference Include=\"..\\Shop.Generators\\Shop.Generators.csproj\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\" />";
    private const string GeneratorPath = "src/Shop.Generators/ShopGenerator.cs";
    private const string Generated = "namespace Shop;\n\npublic static class Generated\n{\n    public static int A() => 1;\n}\n";

    [Test]
    public async Task Run_When_APublicMemberWasRemoved_Then_BumpShouldBeMajor()
    {
        using var release = new Release(order: "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n\n    public int Total() => 2;\n}\n");
        release.Repository.Write(Release.OrderPath, Release.Order);

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop against its project at v.1.0.0").And.Contain("and its public API against Shop 1.0.0: major changes.")
            .And.Contain("MA").And.Contain("'Shop.Order.Total()'").And.NotContain("SVA1003");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("level").GetString().Should().Be("major");
    }

    [Test]
    public async Task Run_When_APublicTypeWasAdded_Then_BumpShouldBeMinor()
    {
        using var release = new Release();
        release.Repository.Write("src/Shop/Customer.cs", "namespace Shop;\n\npublic class Customer { }\n");

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("  MI03 minor: The class 'Shop.Customer' was added. (Shop.dll, net10.0) at src/Shop/Customer.cs(3)");
    }

    [Test]
    public async Task Run_When_ASignatureChanged_Then_BumpShouldBeMajor()
    {
        using var release = new Release();
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Order.Count").And.Contain("at src/Shop/Order.cs(5)");
    }

    [Test]
    public async Task Run_When_ObsoleteWithAnErrorWasAdded_Then_BumpShouldBeMajor()
    {
        using var release = new Release();
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("    public int Count()", "    [System.Obsolete(\"Use another.\", true)]\n    public int Count()"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("  MA46 major: The attribute 'System.ObsoleteAttribute' was added to the method 'Shop.Order.Count()'.");
    }

    [Test]
    public async Task Run_When_TheApiThatAGeneratorOfTheRepositoryMakesChanged_Then_TheGeneratedApiShouldBeCompared()
    {
        using var release = new Release(items: GeneratorReference, setUp: repository => WriteGenerator(repository, Generated));
        WriteGenerator(release.Repository, Generated.Replace("public static int A() => 1;", "public static int B() => 1;"));

        var result = await release.RunAsync();

        // The generator is compiled from its project and run in memory, as the build runs it, so the method that it no longer makes is removed.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Generated.A()'").And.Contain("'Shop.Generated.B()'").And.NotContain("SVA1003");
    }

    [Test]
    public async Task Run_When_AGeneratorOfTheRepositoryThrows_Then_TheApiShouldNotBeComparedWithAWarning()
    {
        using var release = new Release(items: GeneratorReference, setUp: repository => WriteGenerator(repository, Generated));
        release.Repository.Write(GeneratorPath, GeneratorSource(Generated).Replace("context.RegisterPostInitializationOutput(", "throw new System.InvalidOperationException(\"Broken.\");\n        context.RegisterPostInitializationOutput("));

        var result = await release.RunAsync();

        // The build would only warn about the generator, so the prediction does not fail, and it does not pass the API off as compared either.
        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("  The public API was not compared: the assemblies of Shop could not be compiled from its project:")
            .And.Contain("Broken.")
            .And.Contain("warning SVA1003: The bump is predicted from the projects before the build, and the public API of Shop was not compared");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var package = resultFile.RootElement.GetProperty("packages").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "Shop");
        package.GetProperty("apiCompared").GetBoolean().Should().BeFalse();
        package.GetProperty("apiNote").GetString().Should().Contain("Broken.");
        package.GetProperty("apiBase").ValueKind.Should().Be(JsonValueKind.Null);
        result.Error.Should().Contain("Shop against its project at v.1.0.0").And.NotContain("its public API against Shop 1.0.0");
    }

    [Test]
    public async Task Run_When_AGeneratorOfTheRepositoryWritesToTheConsole_Then_TheOutputShouldOnlyHaveTheBump()
    {
        using var release = new Release(items: GeneratorReference, setUp: repository => WriteGenerator(repository, Generated));
        release.Repository.Write(GeneratorPath, GeneratorSource(Generated).Replace("context.RegisterPostInitializationOutput(", "System.Console.WriteLine(\"ShopGenerator: initializing\");\n        context.RegisterPostInitializationOutput("));
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        // The generator runs in the process of sva, whose standard output a pipeline reads the bump from. A build shows the output of a generator to nobody.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("ShopGenerator: initializing");
    }

    [Test]
    [Arguments(false, "patch")]
    [Arguments(true, "minor")]
    public async Task Run_When_AGeneratorNeedsANewerCompilerThanTheSdkHas_Then_ItShouldOnlyRunWhenTheProjectIsBuiltWithANewerOne(bool hasCompilerOfItsOwn, string bump)
    {
        // The compiler that the tests run with is newer than the one of .NET 10, whose build only warns that it does not run the generator.
        var sdk = await GetSdkAsync(10);
        if (sdk == null)
        {
            Skip.Test("No SDK of .NET 10 is installed.");
        }

        var compiler = typeof(Compilation).Assembly.Location;
        if (await GetCompilerVersionAsync(sdk) >= typeof(Compilation).Assembly.GetName().Version)
        {
            Skip.Test($"The compiler of the SDK {sdk} is not older than the one of the tests.");
        }

        using var compilerDirectory = new TemporaryDirectory();
        using var release = new Release(items: GeneratorReference, setUp: repository =>
        {
            repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n");
            WriteGenerator(repository, Generated, compiler);
        });
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));
        if (hasCompilerOfItsOwn)
        {
            WriteCompiler(compilerDirectory, File.ReadAllBytes(compiler));
            release.Repository.Write("src/Shop/Directory.Build.props", CompilerProperty(compilerDirectory));
        }

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(bump + Environment.NewLine, result.Error);
        if (hasCompilerOfItsOwn)
        {
            result.Error.Should().Contain("'Shop.Generated'").And.NotContain("CS9057");
        }
        else
        {
            result.Error.Should().NotContain("'Shop.Generated'").And.Contain("warning SVA1003: The source generators of Shop.Generators.csproj (net10.0) were built for the compiler").And.Contain("CS9057");
        }
    }

    [Test]
    [Arguments(false, "major")]
    [Arguments(true, "minor")]
    public async Task Run_When_OnlyOneSideIsBuiltWithACompilerThatDoesNotRunTheGenerator_Then_AWarningShouldTellWhich(bool isBase, string bump)
    {
        // The compiler of the project is older than the one that the generator was built for, before or after the change, so the API of the generator is only on the other side.
        using var compilerDirectory = new TemporaryDirectory();
        using var compilerImage = new MemoryStream();
        CSharpCompilation.Create(
            "Microsoft.CodeAnalysis",
            [CSharpSyntaxTree.ParseText("[assembly: System.Reflection.AssemblyVersion(\"4.0.0.0\")]")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(compilerImage).Success.Should().BeTrue();
        WriteCompiler(compilerDirectory, compilerImage.ToArray());
        const string propertiesPath = "src/Shop/Directory.Build.props";
        const string noProperties = "<Project />\n";
        using var release = new Release(
            tag: false,
            items: GeneratorReference,
            setUp: repository =>
            {
                WriteGenerator(repository, Generated);
                repository.Write(propertiesPath, isBase ? CompilerProperty(compilerDirectory) : noProperties);
            });
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(propertiesPath, isBase ? noProperties : CompilerProperty(compilerDirectory));
        await release.PrepareAsync();

        var result = await release.RunToolAsync("src", "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(bump + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Generated'").And.Contain("CS9057");
        if (isBase)
        {
            result.Error.Should().Contain("warning SVA1003: At ").And.NotContain("warning SVA1003: The source generators of");
        }
        else
        {
            result.Error.Should().Contain("warning SVA1003: The source generators of").And.NotContain("warning SVA1003: At ");
        }
    }

    [Test]
    public async Task Run_When_ALibraryReferencesAnotherOfTheRepository_Then_BothShouldBeComparedWithTheOtherCompiledFromItsProject()
    {
        const string money = "namespace Shop.Core;\n\npublic class Money\n{\n    public decimal Amount => 0;\n\n    public string Currency => \"EUR\";\n}\n";
        using var release = new Release(
            items: "<ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />",
            order: "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new();\n}\n",
            setUp: repository =>
            {
                repository.Write("src/Shop.Core/Shop.Core.csproj", Release.Library());
                repository.Write("src/Shop.Core/Money.cs", money);
            });
        release.Repository.Write("src/Shop.Core/Money.cs", money.Replace("\n\n    public string Currency => \"EUR\";", string.Empty));

        var result = await release.RunAsync();

        // Shop is compiled against Shop.Core as it is now, which is not built, and its own API did not change.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Core against its project at v.1.0.0").And.Contain("and its public API against Shop.Core 1.0.0: major changes.")
            .And.Contain("'Shop.Core.Money.Currency'")
            .And.Contain("and its public API against Shop 1.0.0: no change that the comparison sees.");
    }

    [Test]
    public async Task Run_When_APublicMemberOfOneFrameworkWasRemoved_Then_TheFindingShouldNameOnlyThatFramework()
    {
        const string order = "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n#if NET10_0_OR_GREATER\n\n    public int Total() => 2;\n#endif\n}\n";
        using var release = new Release(targetFrameworks: "net8.0;net10.0", order: order);
        release.Repository.Write(Release.OrderPath, order.Replace("#if NET10_0_OR_GREATER\n\n    public int Total() => 2;\n#endif\n", string.Empty));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Order.Total()'").And.Contain("(Shop.dll, net10.0)");
    }

    [Test]
    public async Task Run_When_APackedProjectIsNotCSharp_Then_ItsApiShouldNotBeComparedWithAWarning()
    {
        using var release = new Release(setUp: repository => WriteVisualBasic(repository, isPackable: true));
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        var result = await release.RunAsync();

        // A build compiles VB with its own compiler, which the prediction does not run, so the API of its package is not compared, and the API of the others is.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("The public API was not compared: the assemblies of Shop.Basket could not be compiled from its project: net10.0: it is a VB project, and only C# projects are compiled.")
            .And.Contain("warning SVA1003: The bump is predicted from the projects before the build, and the public API of Shop.Basket was not compared");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var packages = resultFile.RootElement.GetProperty("packages").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!, x => x.GetProperty("apiCompared").GetBoolean());
        packages.Should().Equal(new Dictionary<string, bool> { ["Shop"] = true, ["Shop.Basket"] = false });
    }

    [Test]
    public async Task Run_When_AProjectThatIsNotCSharpIsOnlyBuiltFirst_Then_ThePredictionShouldNotNoticeIt()
    {
        using var release = new Release(items: "<ProjectReference Include=\"..\\Shop.Basket\\Shop.Basket.vbproj\" ReferenceOutputAssembly=\"false\" />", setUp: repository => WriteVisualBasic(repository, isPackable: false));
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Order.Count()'").And.NotContain("SVA1003");
    }

    [Test]
    [Arguments("<IncludeBuildOutput>false</IncludeBuildOutput><NoWarn>NU5128</NoWarn>", "<ProjectReference Include=\"..\\Shop\\Shop.csproj\" />")]
    [Arguments("<OutputType>Exe</OutputType><PackAsTool>true</PackAsTool><ToolCommandName>shop-all</ToolCommandName>", "")]
    public async Task Run_When_APackageHasNoAssembliesToCompileAgainstAndADeclarationChanged_Then_ItsApiShouldBeComparedWithoutChangedDeclarations(string properties, string items)
    {
        // A package that only brings others, or a .NET tool, packs no assemblies that code compiles against, as its package from a build has none: there is no public API that the declarations could change.
        const string marker = "namespace Shop.All;\n\npublic static class Marker\n{\n    public static void Main() { }\n}\n";
        using var release = new Release(setUp: repository =>
        {
            repository.Write("src/Shop.All/Shop.All.csproj", Release.Library(properties, items));
            repository.Write("src/Shop.All/Marker.cs", marker);
        });
        release.Repository.Write("src/Shop.All/Marker.cs", marker.Replace("    public static void Main() { }\n", "    public static void Main() { }\n\n    public static int Count() => 1;\n"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.All against its project at v.1.0.0").And.NotContain("The public API was not compared").And.NotContain("the public API of Shop.All was not compared");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var package = resultFile.RootElement.GetProperty("packages").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "Shop.All");
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("apiNote").ValueKind.Should().Be(JsonValueKind.Null);
        package.TryGetProperty("changedDeclarations", out _).Should().BeFalse();
    }

    [Test]
    public async Task Run_When_TheApiUsesATypeOfAPackageThatWasAdded_Then_TheTypeShouldBeReadFromItsProject()
    {
        using var release = new Release(order: "namespace Shop;\n\npublic class Order : System.IDisposable\n{\n    public void Dispose() { }\n\n    public int Count() => 1;\n}\n");
        release.Repository.Write("src/Shop.Core/Shop.Core.csproj", Release.Library());
        release.Repository.Write("src/Shop.Core/Disposable.cs", "namespace Shop.Core;\n\npublic class Disposable : System.IDisposable\n{\n    public void Dispose() { }\n}\n");
        release.Repository.Write(Release.LibraryProjectPath, Release.Library(items: "<ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />"));
        release.Repository.Write(Release.OrderPath, "namespace Shop;\n\npublic class Order : Shop.Core.Disposable\n{\n    public int Count() => 1;\n}\n");

        var result = await release.RunAsync();

        // Shop.Core has no package yet, and its project is not built, so its compilation tells that Order still implements IDisposable, as a comparison of the packages would.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("minor" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("  MI06 minor: The class 'Shop.Order' now derives from 'Shop.Core.Disposable'.").And.NotContain("MA11").And.NotContain("MA18");
    }

    [Test]
    public async Task Run_When_XamlUsesATypeOfItsProject_Then_TheTypeHelperOfTheDesignTimeBuildShouldNotBeCompared()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("WPF is built on Windows only.");
        }

        using var release = new Release(
            targetFrameworks: "net10.0-windows",
            setUp: repository =>
            {
                repository.Write(Release.LibraryProjectPath, Release.Library("<UseWPF>true</UseWPF>", targetFrameworks: "net10.0-windows"));
                repository.Write("src/Shop/View.xaml", "<UserControl x:Class=\"Shop.View\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"clr-namespace:Shop\">\n  <local:Inner x:Name=\"inner\" />\n</UserControl>\n");
                repository.Write("src/Shop/View.xaml.cs", "namespace Shop;\n\npublic class Inner : System.Windows.Controls.Control\n{\n}\n\npublic partial class View : System.Windows.Controls.UserControl\n{\n    public View() => this.InitializeComponent();\n}\n");
            });
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        // The design-time build generates XamlGeneratedNamespace.GeneratedInternalTypeHelper for XAML that uses a type of its project, and a build only when the type is internal.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("GeneratedInternalTypeHelper");
    }

    [Test]
    [Arguments("release", "", "patch")]
    [Arguments("sources", "", "patch")]
    [Arguments("release", "public", "major")]
    [Arguments("sources", "public", "major")]
    public async Task Run_When_AnSdkOfDotnet8CompilesXaml_Then_WhatItGeneratesShouldBeCompared(string baseKind, string fieldModifier, string expectedBump)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("WPF is built on Windows only.");
        }

        var sdk = await GetSdkAsync(8);
        if (sdk == null)
        {
            Skip.Test("No SDK of .NET 8 is installed.");
        }

        static string View(string fieldModifier)
        {
            var modifier = fieldModifier.Length > 0 ? $" x:FieldModifier=\"{fieldModifier}\"" : string.Empty;
            return $"<UserControl x:Class=\"Shop.View\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"clr-namespace:Shop\">\n  <StackPanel>\n    <local:Inner x:Name=\"inner\" />\n    <Button x:Name=\"button\"{modifier} />\n  </StackPanel>\n</UserControl>\n";
        }

        using var release = new Release(
            targetFrameworks: "net8.0-windows",
            setUp: repository =>
            {
                repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n");
                repository.Write(Release.LibraryProjectPath, Release.Library("<UseWPF>true</UseWPF>", targetFrameworks: "net8.0-windows"));

                // A target that a project puts before the compiler finds the generated sources, as in a build.
                repository.Write("src/Shop/Directory.Build.targets", "<Project>\n  <Target Name=\"CheckSources\" BeforeTargets=\"CoreCompile\">\n    <PropertyGroup><SourceNames>@(Compile->'%(Filename)')</SourceNames></PropertyGroup>\n    <Error Condition=\"!$(SourceNames.Contains('View.g'))\" Text=\"The XAML is not compiled yet.\" />\n  </Target>\n</Project>\n");
                repository.Write("src/Shop/View.xaml", View(fieldModifier));
                repository.Write("src/Shop/View.xaml.cs", "namespace Shop;\n\npublic class Inner : System.Windows.Controls.Control\n{\n}\n\npublic partial class View : System.Windows.Controls.UserControl\n{\n    public View() => this.InitializeComponent();\n}\n");
            });
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));
        release.Repository.Write("src/Shop/View.xaml", View(string.Empty));
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync("src", "--base", baseKind);

        // That SDK only compiles the XAML of a design-time build in Visual Studio, and without it, InitializeComponent and the fields of the elements would be missing.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("InitializeComponent").And.NotContain("IComponentConnector").And.NotContain("GeneratedInternalTypeHelper");
        if (expectedBump == "major")
        {
            result.Error.Should().Contain("Shop.View.button");
        }

        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    [Arguments(8, "release", "", "patch")]
    [Arguments(8, "sources", "", "patch")]
    [Arguments(8, "release", "src/Shop/View.xaml", "major")]
    [Arguments(8, "sources", "src/Shop/View.xaml", "major")]
    [Arguments(null, "release", "", "patch")]
    [Arguments(null, "sources", "", "patch")]
    [Arguments(null, "sources", "src/Shop/View.xaml", "major")]
    [Arguments(null, "sources", "src/Shop.Controls/Fancy.xaml", "major")]
    public async Task Run_When_XamlUsesTypesOfOtherProjects_Then_WhatItGeneratesShouldBeCompared(int? sdkMajor, string baseKind, string changedPath, string expectedBump)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("WPF is built on Windows only.");
        }

        var sdk = sdkMajor is { } major ? await GetSdkAsync(major) : null;
        if (sdkMajor != null && sdk == null)
        {
            Skip.Test($"No SDK of .NET {sdkMajor} is installed.");
        }

        // The XAML of each project uses a type of the one that it references, whose assembly the markup compiler reads, and none of them is built.
        var framework = sdkMajor == null ? "net10.0-windows" : $"net{sdkMajor}.0-windows";
        const string button = "<Button x:Name=\"button\" x:FieldModifier=\"public\" />";
        const string header = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
        static string CodeBehind(string @namespace, string name) => $"namespace {@namespace};\n\npublic partial class {name} : System.Windows.Controls.UserControl\n{{\n    public {name}() => this.InitializeComponent();\n}}\n";
        using var release = new Release(
            targetFrameworks: framework,
            setUp: repository =>
            {
                if (sdk != null)
                {
                    repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n");
                }

                repository.Write("src/Shop.Core/Shop.Core.csproj", Release.Library(targetFrameworks: framework));
                repository.Write("src/Shop.Core/Money.cs", "namespace Shop.Core;\n\npublic class Money\n{\n    public int Amount { get; set; }\n}\n");
                repository.Write("src/Shop.Controls/Shop.Controls.csproj", Release.Library("<UseWPF>true</UseWPF>", "<ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />", framework));
                repository.Write("src/Shop.Controls/Fancy.xaml", $"<UserControl x:Class=\"Shop.Controls.Fancy\" {header} xmlns:core=\"clr-namespace:Shop.Core;assembly=Shop.Core\">\n  <UserControl.Resources><core:Money x:Key=\"money\" Amount=\"1\" /></UserControl.Resources>\n  {button}\n</UserControl>\n");
                repository.Write("src/Shop.Controls/Fancy.xaml.cs", CodeBehind("Shop.Controls", "Fancy"));
                repository.Write(Release.LibraryProjectPath, Release.Library("<UseWPF>true</UseWPF>", "<ProjectReference Include=\"..\\Shop.Controls\\Shop.Controls.csproj\" />", framework));
                repository.Write("src/Shop/View.xaml", $"<UserControl x:Class=\"Shop.View\" {header} xmlns:controls=\"clr-namespace:Shop.Controls;assembly=Shop.Controls\">\n  <StackPanel>\n    <controls:Fancy x:Name=\"fancy\" />\n    {button}\n  </StackPanel>\n</UserControl>\n");
                repository.Write("src/Shop/View.xaml.cs", CodeBehind("Shop", "View"));
            });
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));
        if (changedPath.Length > 0)
        {
            release.Repository.Write(changedPath, File.ReadAllText(release.Repository.GetPath(changedPath)).Replace(button, "<Button x:Name=\"button\" />"));
        }

        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync("src", "--base", baseKind);

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("InitializeComponent").And.NotContain("IComponentConnector").And.NotContain("MC1000");
        if (changedPath.Length > 0)
        {
            result.Error.Should().Contain(changedPath.Contains("Controls") ? "Shop.Controls.Fancy.button" : "Shop.View.button");
        }

        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("packages").EnumerateArray().Should().OnlyContain(x => x.GetProperty("apiCompared").GetBoolean());
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    [Arguments(8, "<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>", "")]
    [Arguments(8, "<WarningsAsErrors>MC3074;MC1000;nullable</WarningsAsErrors>", "")]
    [Arguments(null, "<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>", "")]
    [Arguments(null, "<WarningsAsErrors>MC3074;MC1000;nullable</WarningsAsErrors>", "")]
    [Arguments(null, "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", "")]
    [Arguments(null, "", "<OutDir>$(MSBuildProjectDirectory)\\bin\\own\\</OutDir><TargetPath>$(MSBuildProjectDirectory)\\bin\\own\\Shop.Controls.dll</TargetPath>")]
    [Arguments(null, "<MSBuildWarningsAsErrors>MC3074;MC1000</MSBuildWarningsAsErrors><MSBuildWarningsNotAsErrors>CS0168</MSBuildWarningsNotAsErrors>", "")]
    public async Task Run_When_ProjectsWithXamlSetPropertiesOfTheBuild_Then_WhatItGeneratesShouldBeCompared(int? sdkMajor, string properties, string referencedProperties)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("WPF is built on Windows only.");
        }

        var sdk = sdkMajor is { } major ? await GetSdkAsync(major) : null;
        if (sdkMajor != null && sdk == null)
        {
            Skip.Test($"No SDK of .NET {sdkMajor} is installed.");
        }

        var framework = sdkMajor == null ? "net10.0-windows" : $"net{sdkMajor}.0-windows";
        const string modifier = " x:FieldModifier=\"public\"";
        const string view = "<UserControl x:Class=\"Shop.View\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:controls=\"clr-namespace:Shop.Controls;assembly=Shop.Controls\">\n  <controls:Fancy x:Name=\"fancy\"" + modifier + " />\n</UserControl>\n";
        using var release = new Release(
            targetFrameworks: framework,
            setUp: repository =>
            {
                if (sdk != null)
                {
                    repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n");
                }

                repository.Write("src/Shop.Controls/Shop.Controls.csproj", Release.Library("<UseWPF>true</UseWPF>" + referencedProperties, targetFrameworks: framework));
                if (properties.Contains("<MSBuildTreatWarningsAsErrors>"))
                {
                    // The project still finds what it sets, when it is evaluated and when it is built.
                    repository.Write("src/Shop/Directory.Build.targets", "<Project>\n  <PropertyGroup><Seen>$(MSBuildTreatWarningsAsErrors)</Seen></PropertyGroup>\n  <Target Name=\"CheckProperty\" BeforeTargets=\"CoreCompile\">\n    <Error Condition=\"'$(Seen)' != 'true' or '$(MSBuildTreatWarningsAsErrors)' != 'true'\" Text=\"The property of the project was replaced.\" />\n  </Target>\n</Project>\n");
                }

                repository.Write("src/Shop.Controls/Fancy.cs", "namespace Shop.Controls;\n\npublic class Fancy : System.Windows.Controls.Button\n{\n}\n");
                repository.Write(Release.LibraryProjectPath, Release.Library("<UseWPF>true</UseWPF>" + properties, "<ProjectReference Include=\"..\\Shop.Controls\\Shop.Controls.csproj\" />", framework));
                repository.Write("src/Shop/View.xaml", view);
                repository.Write("src/Shop/View.xaml.cs", "namespace Shop;\n\npublic partial class View : System.Windows.Controls.UserControl\n{\n    public View() => this.InitializeComponent();\n}\n");
            });
        release.Repository.Write("src/Shop/View.xaml", view.Replace(modifier, string.Empty));
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync("src", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.View.fancy").And.NotContain("XAML could not be compiled");
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    public async Task Run_When_XamlCannotBeCompiled_Then_TheApiShouldNotBeCompared()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("WPF is built on Windows only.");
        }

        const string view = "<UserControl x:Class=\"Shop.View\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Button />\n</UserControl>\n";
        using var release = new Release(
            targetFrameworks: "net10.0-windows",
            setUp: repository =>
            {
                repository.Write(Release.LibraryProjectPath, Release.Library("<UseWPF>true</UseWPF>", targetFrameworks: "net10.0-windows"));
                repository.Write("src/Shop/View.xaml", view);
                repository.Write("src/Shop/View.xaml.cs", "namespace Shop;\n\npublic partial class View : System.Windows.Controls.UserControl\n{\n    public View() => this.InitializeComponent();\n}\n");
            });
        release.Repository.Write("src/Shop/View.xaml", view.Replace("<Button />", "<Buton />"));

        var result = await release.RunAsync();

        // A design-time build goes on without what the XAML generates, which would be told as removed.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("warning SVA1003").And.Contain("its XAML could not be compiled").And.Contain("MC3074").And.Contain("Buton").And.NotContain("InitializeComponent()' was removed");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("packages")[0].GetProperty("apiCompared").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task Run_When_GlobalJsonPinsAnSdkOfDotnet8_Then_ThePredictionShouldUseIt()
    {
        var sdk = await GetSdkAsync(8);
        if (sdk == null)
        {
            Skip.Test("No SDK of .NET 8 is installed.");
        }

        using var release = new Release(targetFrameworks: "net8.0", setUp: repository => repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n"));
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        var result = await release.RunAsync();

        // The build host runs the MSBuild of that SDK on its runtime.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("sdk").GetProperty("version").GetString().Should().Be(sdk);
        resultFile.RootElement.GetProperty("packages")[0].GetProperty("apiCompared").GetBoolean().Should().BeTrue();
    }

    [Test]
    [Arguments("net10.0")]
    [Arguments("net8.0;net10.0")]
    public async Task Run_When_PackagesChainTheirImportsBeforeTheCommonTargets_Then_ThePredictionShouldKeepTheChain(string targetFrameworks)
    {
        // As the packages of the Windows App SDK do, which WinUI and MAUI projects have: each sets the import to a file of its own, which imports the one before it, and fails the build when that was replaced.
        // What a restore imports for a project with several target frameworks is only there for one of them.
        using var release = new Release(targetFrameworks: targetFrameworks, setUp: repository =>
        {
            const string checks = "<Error Condition=\"'$(IsFirstImported)' != 'true' or '$(IsSecondImported)' != 'true'\" Text=\"The chain of imports is broken.\" />";
            repository.Write("Directory.Build.targets", $"<Project InitialTargets=\"CheckImports\">\n  <Target Name=\"CheckImports\" Condition=\"'$(TargetFramework)' != ''\">\n    {checks}\n  </Target>\n</Project>\n");
            var properties = string.Empty;
            foreach (var name in new[] { "First", "Second" })
            {
                properties += $"<Previous{name}>$(CustomBeforeMicrosoftCommonTargets)</Previous{name}><CustomBeforeMicrosoftCommonTargets>$(MSBuildThisFileDirectory){name}.targets</CustomBeforeMicrosoftCommonTargets>";
                repository.Write($"src/Shop/{name}.targets", $"<Project>\n  <PropertyGroup><Is{name}Imported>true</Is{name}Imported><DefineConstants>$(DefineConstants);{name.ToUpperInvariant()}</DefineConstants></PropertyGroup>\n  <Import Project=\"$(Previous{name})\" Condition=\"'$(Previous{name})' != ''\" />\n</Project>\n");
            }

            var condition = targetFrameworks.Contains(';') ? " Condition=\"'$(TargetFramework)' != ''\"" : string.Empty;
            repository.Write("src/Shop/Directory.Build.props", $"<Project>\n  <PropertyGroup{condition}>{properties}</PropertyGroup>\n</Project>\n");
        });
        release.Repository.Write(Release.OrderPath, "namespace Shop;\n\npublic class Order\n{\n#if !FIRST || !SECOND\n    public int Count() => 1;\n#endif\n}\n");
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync();

        // The member is only compiled without the files of the chain, so its removal tells that the compiler arguments have what they set.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Order.Count()'");
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    [Arguments("CustomBeforeMicrosoftCommonTargets", "Directory.Build.props")]
    [Arguments("CustomBeforeMicrosoftCSharpTargets", "Directory.Build.props")]
    [Arguments("CustomBeforeMicrosoftCommonTargets", "Shop.csproj")]
    [Arguments("CustomBeforeMicrosoftCommonProps", null)]
    public async Task Run_When_AProjectSetsAFileThatIsImportedBeforeTheTargets_Then_ThePredictionShouldImportItAsWell(string property, string? conditionedFile)
    {
        // The file is only set for each of the frameworks, as a restore does it, except for the one that is imported before the framework is known.
        var isConditioned = conditionedFile != null;
        var properties = $"<PropertyGroup{(isConditioned ? " Condition=\"'$(TargetFramework)' != ''\"" : string.Empty)}><{property}>$(MSBuildThisFileDirectory)Before.targets</{property}></PropertyGroup>";
        using var release = new Release(targetFrameworks: "net8.0;net10.0", setUp: repository =>
        {
            repository.Write("src/Shop/Before.targets", "<Project>\n  <PropertyGroup><DefineConstants>$(DefineConstants);BEFORE</DefineConstants></PropertyGroup>\n</Project>\n");
            if (conditionedFile == "Shop.csproj")
            {
                repository.Write(Release.LibraryProjectPath, Release.Library($"</PropertyGroup>{properties}<PropertyGroup>", targetFrameworks: "net8.0;net10.0"));
            }
            else
            {
                repository.Write("src/Shop/Directory.Build.props", $"<Project>\n  {properties}\n</Project>\n");
            }
        });
        release.Repository.Write(Release.OrderPath, "namespace Shop;\n\npublic class Order\n{\n#if BEFORE\n    public int Count() => 1;\n#endif\n}\n");
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync();

        // Without the file, the member would be told as removed, which is a major change.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine, result.Error);
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    [Arguments("CustomBeforeMicrosoftCommonTargets")]
    [Arguments("CustomBeforeMicrosoftCSharpTargets")]
    public async Task Run_When_AProjectOnlySetsAFileThatIsImportedBeforeTheTargetsWhenThereIsNone_Then_ThePredictionShouldImportIt(string property)
    {
        using var release = new Release(setUp: repository =>
        {
            repository.Write("src/Shop/Before.targets", "<Project>\n  <PropertyGroup><DefineConstants>$(DefineConstants);BEFORE</DefineConstants></PropertyGroup>\n</Project>\n");
            repository.Write(Release.LibraryProjectPath, Release.Library($"<{property} Condition=\"'$({property})' == ''\">$(MSBuildThisFileDirectory)Before.targets</{property}>"));
        });
        release.Repository.Write(Release.OrderPath, "namespace Shop;\n\npublic class Order\n{\n#if BEFORE\n    public int Count() => 1;\n#endif\n}\n");

        var result = await release.RunAsync();

        // Without the file, the member would be told as removed, which is a major change.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("none" + Environment.NewLine, result.Error);
    }

    [Test]
    public async Task Run_When_AProjectSetsItsPathsOrHasNoLanguage_Then_TheRepositoryShouldNotChange()
    {
        // The .user file is imported by the targets, after the content of the project. A project without the targets of a language, as Microsoft.Build.NoTargets makes it, is asked for its paths as well.
        using var release = new Release(items: "<ProjectReference Include=\"..\\Assets\\Assets.csproj\" ReferenceOutputAssembly=\"false\" />", setUp: repository =>
        {
            repository.Write("src/Shop/Shop.csproj.user", "<Project>\n  <PropertyGroup><OutputPath>userout/</OutputPath><OutDir>userout2/</OutDir></PropertyGroup>\n</Project>\n");
            repository.Write("src/Assets/Assets.csproj", "<Project>\n  <Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" />\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework><IsPackable>false</IsPackable><CopyBuildOutputToOutputDirectory>false</CopyBuildOutputToOutputDirectory><SkipCopyBuildProduct>true</SkipCopyBuildProduct><ProduceReferenceAssembly>false</ProduceReferenceAssembly><GenerateDependencyFile>false</GenerateDependencyFile><LanguageTargets>$(MSBuildToolsPath)\\Microsoft.Common.targets</LanguageTargets></PropertyGroup>\n  <Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" />\n  <Target Name=\"CoreCompile\" />\n  <Target Name=\"CreateManifestResourceNames\" />\n</Project>\n");
        });
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));
        await release.PrepareAsync();

        // The folders of the release are gone, as in a fresh clone, so that it shows when the prediction makes them again.
        foreach (var folder in new[] { "src/Shop/userout", "src/Shop/userout2", "src/Shop/bin", "src/Shop/obj/Release", "src/Assets/bin", "src/Assets/obj/Release" }.Select(x => release.Repository.GetPath(x)).Where(Directory.Exists))
        {
            Directory.Delete(folder, true);
        }

        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    [Arguments("release", "patch")]
    [Arguments("sources", "major")]
    public async Task Run_When_TheReleaseHasWhatTheXamlCompilerOfTheWindowsAppSdkAdds_Then_OnlyTheSourcesOfTheBaseShouldBeCompared(string baseKind, string expectedBump)
    {
        // The compiler of the Windows App SDK is not there on every platform, so a file that only a real build compiles stands for what it generates.
        const string order = "namespace Shop;\n\npublic partial class Order\n{\n    public int Count() => 1;\n\n    public int Total() => 2;\n}\n";
        using var release = new Release(order: order, setUp: repository =>
        {
            repository.Write("src/Shop/Generated/Xaml.cs", "namespace Shop.Shop_XamlTypeInfo\n{\n    public class XamlMetaDataProvider { }\n}\n\nnamespace Shop\n{\n    public partial class Order\n    {\n        public void InitializeComponent() { }\n    }\n}\n");
            repository.Write("src/Shop/Directory.Build.targets", "<Project>\n  <ItemGroup Condition=\"'$(DesignTimeBuild)' == 'true'\">\n    <Compile Remove=\"Generated/Xaml.cs\" />\n  </ItemGroup>\n</Project>\n");
        });
        release.Repository.Write(Release.OrderPath, order.Replace("\n    public int Total() => 2;\n", string.Empty));

        var result = await release.RunAsync("src", true, "--base", baseKind);

        // Nothing that the compiler adds is told as removed, and a comparison without the release sees what was removed.
        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine, result.Error);
        result.Error.Should().NotContain("InitializeComponent").And.NotContain("XamlMetaDataProvider");
        if (baseKind == "release")
        {
            result.Error.Should().Contain("The public API was not compared: the XAML compiler of the Windows App SDK added public types and members to the assemblies of Shop 1.0.0").And.Contain("the public API of Shop was not compared").And.NotContain("shows no difference for it");
        }
        else
        {
            result.Error.Should().Contain("'Shop.Order.Total()'");
        }
    }

    [Test]
    public async Task Run_When_TheProjectsArePredicted_Then_TheRepositoryShouldNotChange()
    {
        using var release = new Release(
            items: "<ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />",
            order: "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new();\n}\n",
            setUp: repository =>
            {
                repository.Write("src/Shop.Core/Shop.Core.csproj", Release.Library());
                repository.Write("src/Shop.Core/Money.cs", "namespace Shop.Core;\n\npublic class Money { }\n");
            });
        release.Repository.Write(Release.OrderPath, "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new() ;\n}\n");
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync();

        // The design-time builds write to a folder of sva: no file or folder of the repository is added, changed or removed, also in bin and obj.
        result.ExitCode.Should().Be(0, result.Error);
        Snapshot(release.Repository.Path).Should().Equal(before);
    }

    [Test]
    public async Task Run_When_TheReleasePackageIsMissing_Then_ExitCodeShouldBeOneWithThePackage()
    {
        using var release = new Release();
        foreach (var package in Directory.GetFiles(release.FeedPath, "Shop.1.0.0.nupkg"))
        {
            File.Delete(package);
        }

        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        // Without the release, the API that a build would be compared with is not known.
        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SVA1001: The packages of v.1.0.0").And.Contain("are not found: Shop 1.0.0 is in neither the global packages folder nor the NuGet sources of the repository");
    }

    [Test]
    public async Task Run_When_TheBaseHasNoVersion_Then_TheApiShouldNotBeComparedWithAWarning()
    {
        using var release = new Release();
        release.Repository.Write("README.md", "# Shop\n");
        release.Repository.Commit("Readme");
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        // The commit after the release has no tag, so it has no version.
        var result = await release.RunAsync("src", true, "--since", "commit:HEAD~1");

        result.ExitCode.Should().Be(0, result.Error);
        result.Error.Should().Contain("has no version, so there is no release to compare the public API with");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("apiCompared").GetBoolean().Should().BeFalse();
        package.GetProperty("apiBase").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public async Task Run_When_TheBaseIsTheCommitOfTheReleaseWithItsVersion_Then_TheApiShouldBeComparedWithTheRelease()
    {
        using var release = new Release();
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        // The commit names no release, and the version that it was released as tells which packages the API is compared with, as the name of its tag does.
        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("and its public API against Shop 1.0.0: major changes.")
            .And.Contain("Shop.Order.Count").And.Contain("at src/Shop/Order.cs(5)")
            .And.NotContain("The next version")
            .And.NotContain("has no version");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
        resultFile.RootElement.TryGetProperty("nextVersion", out _).Should().BeFalse();
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("apiBase").GetString().Should().Be("package");
    }

    [Test]
    public async Task Run_When_TheProjectsAreNotRestored_Then_ExitCodeShouldBeOneWithTheRestore()
    {
        using var release = new Release();
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));
        Directory.Delete(release.Repository.GetPath("src/Shop/obj"), true);

        var result = await release.RunAsync(restores: false);

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SVA1001:").And.Contain("Shop.csproj' is not restored").And.Contain("Restore the projects before the prediction");
    }

    [Test]
    public async Task Run_When_TheRestoreIsOutOfDate_Then_ExitCodeShouldBeOneWithTheRestore()
    {
        // The release was packed, and so restored, with the version before.
        using var release = new Release(centralPackages: "<PackageVersion Include=\"Newtonsoft.Json\" Version=\"12.0.3\" />");
        release.Repository.Write("Directory.Packages.props", Release.CentralPackages("<PackageVersion Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"));

        var result = await release.RunAsync(restores: false);

        result.ExitCode.Should().Be(1);
        result.Error.Should().Contain("error SVA1001:").And.Contain("is out of date: net10.0 references Newtonsoft.Json [13.0.3, ), and the assets file has [12.0.3, ).");
    }

    [Test]
    public async Task Run_When_GlobalJsonPinsAnSdk_Then_ThePredictionShouldUseIt()
    {
        var sdk = await GetPinnableSdkAsync();
        using var release = new Release(setUp: repository => repository.Write("global.json", $"{{\n  \"sdk\": {{\n    \"version\": \"{sdk}\",\n    \"rollForward\": \"disable\"\n  }}\n}}\n"));
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("=> 1;", "=> 2;"));

        var result = await release.RunAsync();

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("patch" + Environment.NewLine, result.Error);
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("sdk").GetProperty("version").GetString().Should().Be(sdk);
        resultFile.RootElement.GetProperty("packages")[0].GetProperty("apiCompared").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task Run_When_APublicMemberWasRemovedAndTheBaseIsComparedWithItsSources_Then_BumpShouldBeMajorWithoutAPackageOfTheRelease()
    {
        // The release was not packed: the API is compared with the projects at the commit of the release, compiled as the projects are.
        using var release = new Release(order: "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n\n    public int Total() => 2;\n}\n", tag: false);
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(Release.OrderPath, Release.Order);
        await release.PrepareAsync();
        var before = Snapshot(release.Repository.Path);

        var result = await release.RunToolAsync("src", "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("which are restored in a temporary copy and compiled as the projects are (--base sources), so no package of the release is read")
            .And.Contain("Shop against its project at").And.Contain("and its public API against the one compiled from it: major changes.")
            .And.Contain("'Shop.Order.Total()'").And.Contain("at src/Shop/Order.cs(7) before the change")
            .And.NotContain("The next version")
            .And.NotContain("SVA1001").And.NotContain("are not found");
        Directory.EnumerateFileSystemEntries(release.FeedPath).Should().BeEmpty();
        Directory.Exists(Path.Combine(release.GlobalPackagesPath, "shop")).Should().BeFalse();
        Snapshot(release.Repository.Path).Should().Equal(before);
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("baseVersion").GetString().Should().Be("1.0.0");
        resultFile.RootElement.TryGetProperty("nextVersion", out _).Should().BeFalse();
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("base").GetString().Should().Be("project");
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("apiBase").GetString().Should().Be("sources");
        package.GetProperty("level").GetString().Should().Be("major");
    }

    [Test]
    [Arguments("public int Count() => 2;", "patch", "PA01 patch")]
    [Arguments("// The number of items.\n    public int Count() => 1;", "none", "no change that the comparison sees")]
    public async Task Run_When_NothingPublicChangedAndTheBaseIsComparedWithItsSources_Then_BumpShouldBeThatOfTheChange(string member, string expectedBump, string expectedText)
    {
        using var release = new Release(tag: false);
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", member));

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be(expectedBump + Environment.NewLine, result.Error);
        result.Error.Should().Contain(expectedText).And.NotContain("major").And.NotContain("minor");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var package = resultFile.RootElement.GetProperty("packages")[0];
        package.GetProperty("apiCompared").GetBoolean().Should().BeTrue();
        package.GetProperty("apiBase").GetString().Should().Be("sources");
    }

    [Test]
    public async Task Run_When_TheBaseHasNoVersionAndIsComparedWithItsSources_Then_TheApiShouldBeCompared()
    {
        using var release = new Release(tag: false);
        release.Repository.Write("README.md", "# Shop\n");
        release.Repository.Commit("Readme");
        release.Repository.Write(Release.OrderPath, Release.Order.Replace("public int Count() => 1;", "public long Count() => 1;"));

        // The commit after the release has no version, which the sources at it do not need.
        var result = await release.RunAsync("src", true, "--since", "commit:HEAD~1", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Order.Count").And.NotContain("has no version");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("baseVersion").ValueKind.Should().Be(JsonValueKind.Null);
        resultFile.RootElement.TryGetProperty("nextVersion", out _).Should().BeFalse();
        resultFile.RootElement.GetProperty("packages")[0].GetProperty("apiBase").GetString().Should().Be("sources");
    }

    [Test]
    public async Task Run_When_ALibraryReferencesAnotherAndTheBaseIsComparedWithItsSources_Then_BothShouldBeCompiledAtTheBase()
    {
        using var release = new Release(
            items: "<ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />",
            order: "namespace Shop;\n\npublic class Order\n{\n    public Shop.Core.Money Total() => new();\n}\n",
            tag: false,
            setUp: repository =>
            {
                repository.Write("src/Shop.Core/Shop.Core.csproj", Release.Library());
                repository.Write("src/Shop.Core/Money.cs", "namespace Shop.Core;\n\npublic class Money\n{\n    public int Cents { get; set; }\n}\n");
            });
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write("src/Shop.Core/Money.cs", "namespace Shop.Core;\n\npublic class Money\n{\n}\n");

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("Shop.Core against its project at").And.Contain("Shop.Core.Money.Cents").And.Contain("Shop against its project at");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var packages = resultFile.RootElement.GetProperty("packages").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!, x => x);
        packages["Shop"].GetProperty("level").GetString().Should().Be("none");
        packages["Shop"].GetProperty("apiBase").GetString().Should().Be("sources");
        packages["Shop.Core"].GetProperty("level").GetString().Should().Be("major");
        packages["Shop.Core"].GetProperty("apiBase").GetString().Should().Be("sources");
    }

    [Test]
    public async Task Run_When_APackageWasRemovedAndTheBaseIsComparedWithItsSources_Then_ItShouldBeRemoved()
    {
        using var release = new Release(withMoney: true, tag: false);
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        Directory.Delete(release.Repository.GetPath("src/Shop.Money"), true);

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("MA51 major: Shop.Money was removed");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        resultFile.RootElement.GetProperty("removedPackages")[0].GetProperty("id").GetString().Should().Be("Shop.Money");
        resultFile.RootElement.GetProperty("packages")[0].GetProperty("apiBase").GetString().Should().Be("sources");
    }

    [Test]
    public async Task Run_When_TheBaseCannotBeRestored_Then_ExitCodeShouldBeOneWithTheErrorsOfTheRestore()
    {
        // The feed of the repository does not have the package that the release referenced.
        using var release = new Release(items: "<PackageReference Include=\"Shop.Missing\" Version=\"1.0.0\" />", tag: false);
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(Release.LibraryProjectPath, Release.Library());

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(1);
        result.Output.Should().BeEmpty();
        result.Error.Should().Contain("error SVA1001: The projects at").And.Contain("could not be restored (exit code 1), so their public API cannot be compiled:").And.Contain("NU1101").And.Contain("Shop.Missing");
    }

    [Test]
    public async Task Run_When_TwoProjectsHaveTheSameFileNameAndTheBaseIsComparedWithItsSources_Then_BothShouldBeRestoredAndCompared()
    {
        // A solution refuses two projects of the same name (MSB5004), so the solution that the copy is restored with names them apart.
        using var release = new Release(
            tag: false,
            setUp: repository =>
            {
                repository.Write("src/Legacy/Shop/Shop.csproj", Release.Library("<AssemblyName>Shop.Legacy</AssemblyName><PackageId>Shop.Legacy</PackageId>"));
                repository.Write("src/Legacy/Shop/Cart.cs", "namespace Shop.Legacy;\n\npublic class Cart\n{\n    public int Count() => 1;\n}\n");
            });
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write("src/Legacy/Shop/Cart.cs", "namespace Shop.Legacy;\n\npublic class Cart\n{\n}\n");

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Legacy.Cart.Count()'").And.NotContain("MSB5004").And.NotContain("SVA1001");
        using var resultFile = JsonDocument.Parse(File.ReadAllText(release.ResultFilePath));
        var packages = resultFile.RootElement.GetProperty("packages").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!, x => x);
        packages["Shop"].GetProperty("level").GetString().Should().Be("none");
        packages["Shop"].GetProperty("apiBase").GetString().Should().Be("sources");
        packages["Shop.Legacy"].GetProperty("level").GetString().Should().Be("major");
        packages["Shop.Legacy"].GetProperty("apiBase").GetString().Should().Be("sources");
    }

    [Test]
    public async Task Run_When_TheNuGetConfigIsAboveTheRepositoryAndTheBaseIsComparedWithItsSources_Then_TheBaseShouldBeRestoredWithIt()
    {
        // Only the feed that the NuGet.Config above the repository adds has the package that the projects reference, so the copy of the base is restored with that NuGet.Config as the repository is.
        using var release = new Release(
            order: "namespace Shop;\n\npublic class Order\n{\n    public int Count() => 1;\n\n    public int Total() => 2;\n}\n",
            items: "<PackageReference Include=\"Shop.Feed\" Version=\"1.0.0\" />",
            tag: false,
            isNuGetConfigAboveRepository: true);
        new SamplePackage("Shop.Feed", "1.0.0").WithAssembly("netstandard2.0", "namespace Shop.Feed { public static class Catalog { } }").Write(release.FeedPath);
        var releaseCommit = release.Repository.Git("rev-parse", "HEAD").Trim();
        release.Repository.Write(Release.OrderPath, Release.Order);

        var result = await release.RunAsync("src", true, "--since", $"commit:{releaseCommit}", "--base-version", "1.0.0", "--base", "sources");

        result.ExitCode.Should().Be(0, result.Error);
        result.Output.Should().Be("major" + Environment.NewLine, result.Error);
        result.Error.Should().Contain("'Shop.Order.Total()'")
            .And.Contain("copied as far above the copy: " + Path.Combine(Path.GetDirectoryName(release.Repository.Path)!, "NuGet.Config"))
            .And.NotContain("NU1101").And.NotContain("SVA1001");
    }

    private static void WriteGenerator(Git.Development.IntegrationTests.TemporaryRepository repository, string generated, string? compiler = null)
    {
        // The generator references an old compiler by its path, so that every SDK and sva run it and no package is needed to restore it.
        compiler ??= Path.GetFullPath(typeof(PredictionApiFixture).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "GeneratorCompilerPath").Value!);
        repository.Write(GeneratorProjectPath, Release.Library("<IsPackable>false</IsPackable>", $"<Reference Include=\"Microsoft.CodeAnalysis\" HintPath=\"{compiler}\" Private=\"false\" />", version: null));
        repository.Write(GeneratorPath, GeneratorSource(generated));
    }

    private static void WriteCompiler(TemporaryDirectory directory, byte[] compiler)
    {
        // A project that names the folder is built with that compiler instead of the one of the SDK. MSBuild looks for the executable, which the prediction does not run.
        foreach (var executable in new[] { "csc.dll", "csc.exe", "csc" })
        {
            File.WriteAllText(Path.Combine(directory.Path, executable), string.Empty);
        }

        File.WriteAllBytes(Path.Combine(directory.Path, "Microsoft.CodeAnalysis.dll"), compiler);
    }

    private static string CompilerProperty(TemporaryDirectory directory)
    {
        return $"<Project>\n  <PropertyGroup>\n    <CscToolPath>{directory.Path}</CscToolPath>\n  </PropertyGroup>\n</Project>\n";
    }

    private static void WriteVisualBasic(Git.Development.IntegrationTests.TemporaryRepository repository, bool isPackable)
    {
        repository.Write("src/Shop.Basket/Shop.Basket.vbproj", Release.Library(isPackable ? string.Empty : "<IsPackable>false</IsPackable>"));
        repository.Write("src/Shop.Basket/Basket.vb", "Public Class Basket\n    Public Function Count() As Integer\n        Return 1\n    End Function\nEnd Class\n");
    }

    private static List<string> Snapshot(string directory)
    {
        // Every folder and every file with a hash of its content, without the repository of git.
        return Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(directory, x).Replace('\\', '/'))
            .Where(x => x != ".git" && !x.StartsWith(".git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(x => File.Exists(Path.Combine(directory, x)) ? $"{x} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, x))))}" : $"{x}/")
            .ToList();
    }

    private static string GeneratorSource(string generated)
    {
        return $$""""
            namespace Shop.Generators;

            using Microsoft.CodeAnalysis;

            [Generator]
            public sealed class ShopGenerator : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context)
                {
                    context.RegisterPostInitializationOutput(x => x.AddSource("Generated.g.cs", """
            {{generated}}
            """));
                }
            }

            """";
    }

    private static async Task<Version?> GetCompilerVersionAsync(string sdk)
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--list-sdks") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).First(x => x.StartsWith($"{sdk} [", StringComparison.Ordinal));
        return AssemblyName.GetAssemblyName(Path.Combine(line[(sdk.Length + 2)..^1], sdk, "Roslyn", "bincore", "Microsoft.CodeAnalysis.dll")).Version;
    }

    private static async Task<string?> GetSdkAsync(int major)
    {
        // The newest SDK of a major version of .NET that is released, when one is installed.
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--list-sdks") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Split(' ')[0]).Where(x => !x.Contains('-')).Select(Version.Parse).Where(x => x.Major == major).Max()?.ToString();
    }

    private static async Task<string> GetPinnableSdkAsync()
    {
        // An SDK of .NET 10 when there is one besides the newest, so that the pin is seen to be followed; otherwise the newest.
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--list-sdks") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var versions = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Split(' ')[0]).Where(x => !x.Contains('-')).Select(Version.Parse).ToList();
        var dotnet10 = versions.Where(x => x.Major == 10).ToList();
        return (dotnet10.Count > 0 ? dotnet10.Max() : versions.Max())!.ToString();
    }
}
