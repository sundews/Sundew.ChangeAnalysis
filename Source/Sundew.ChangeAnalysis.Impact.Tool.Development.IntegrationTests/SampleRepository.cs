// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SampleRepository.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using global::TUnit.Core.Interfaces;

/// <summary>
/// A git repository in a temporary directory with a small solution:
/// a library for two target frameworks, a library that references it, and TUnit tests that reference that one.
/// The solution is committed and built once.
/// </summary>
public sealed class SampleRepository : IAsyncInitializer, IAsyncDisposable
{
    public const string SolutionFileName = "Shop.slnx";
    public const string DiscountPolicyPath = "Shop/SeasonalDiscountPolicy.cs";
    public const string RatesPath = "Shop/Rates.cs";
    public const string LibraryName = "Shop";
    public const string ReportingName = "Shop.Reporting";
    public const string TestsName = "Shop.Tests";
    public const string TestingName = "Shop.Testing";
    public const string Configuration = "Debug";
    public const string TargetFramework = "net11.0";
    public const string OtherTargetFramework = "net10.0";

    private const string InitialTag = "initial";
    private const string EmptyProject = "<Project />";
    private const string Solution = """
        <Solution>
          <Project Path="Shop/Shop.csproj" />
          <Project Path="Shop.Reporting/Shop.Reporting.csproj" />
          <Project Path="Shop.Tests/Shop.Tests.csproj" />
        </Solution>
        """;

    private const string LibraryProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFrameworks>net11.0;net10.0</TargetFrameworks>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private const string ReportingProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup>
            <ProjectReference Include="..\Shop\Shop.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string TestProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="TUnit" Version="{0}" />
            <ProjectReference Include="..\Shop.Reporting\Shop.Reporting.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string DiscountPolicyInterface = """
        namespace Shop;

        public interface IDiscountPolicy
        {
            decimal Apply(decimal price);
        }
        """;

    private const string SeasonalDiscountPolicy = """
        namespace Shop;

        public sealed class SeasonalDiscountPolicy : IDiscountPolicy
        {
            public decimal Apply(decimal price)
            {
                return price * 0.9m;
            }
        }
        """;

    private const string NoDiscountPolicy = """
        namespace Shop;

        public sealed class NoDiscountPolicy : IDiscountPolicy
        {
            public decimal Apply(decimal price)
            {
                return price;
            }
        }
        """;

    private const string PriceCalculator = """
        namespace Shop;

        public sealed class PriceCalculator
        {
            private readonly IDiscountPolicy discountPolicy;

            public PriceCalculator(IDiscountPolicy discountPolicy)
            {
                this.discountPolicy = discountPolicy;
            }

            public decimal GetPrice(decimal price, int quantity)
            {
                return this.discountPolicy.Apply(price) * quantity;
            }

            public decimal GetTax(decimal price)
            {
                return price * Rates.Tax;
            }
        }
        """;

    private const string Rates = """
        namespace Shop;

        public static class Rates
        {
            public const decimal Tax = 0.25m;
        }
        """;

    private const string PriceReport = """
        namespace Shop.Reporting;

        public sealed class PriceReport
        {
            private readonly PriceCalculator priceCalculator = new PriceCalculator(new NoDiscountPolicy());

            public string GetPriceLine(decimal price, int quantity)
            {
                return "Price: " + this.priceCalculator.GetPrice(price, quantity);
            }

            public string GetTaxLine(decimal price)
            {
                return "Tax: " + this.priceCalculator.GetTax(price);
            }
        }
        """;

    private const string PriceReportTests = """
        namespace Shop.Tests;

        using Shop.Reporting;

        public class PriceReportTests
        {
            private readonly PriceReport testee = new PriceReport();

            [Test]
            public async Task GetPriceLine_Then_ResultShouldContainPriceTimesQuantity()
            {
                var result = this.testee.GetPriceLine(10, 2);

                await Assert.That(result).IsEqualTo("Price: 20");
            }

            [Test]
            public async Task GetTaxLine_Then_ResultShouldContainAQuarterOfThePrice()
            {
                var result = this.testee.GetTaxLine(100);

                await Assert.That(result).IsEqualTo("Tax: 25.00");
            }
        }
        """;

    private const string TestingProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="TUnit.Core" Version="{0}" />
            <ProjectReference Include="..\Shop.Reporting\Shop.Reporting.csproj" />
          </ItemGroup>
        </Project>
        """;

    private const string PriceReportTestsBase = """
        namespace Shop.Testing;

        using System;
        using Shop.Reporting;
        using TUnit.Core;

        public abstract class PriceReportTestsBase
        {
            [Test]
            public void GetPriceLine_Then_ResultShouldNotBeEmpty()
            {
                if (new PriceReport().GetPriceLine(10, 2).Length == 0)
                {
                    throw new InvalidOperationException("The price line is empty.");
                }
            }
        }
        """;

    private const string SharedPriceChecks = """
        namespace Shop.Testing;

        using System;
        using Shop.Reporting;

        public class SharedPriceChecks
        {
            public void ChecksPriceLine()
            {
                if (new PriceReport().GetPriceLine(10, 2).Length == 0)
                {
                    throw new InvalidOperationException("The price line is empty.");
                }
            }
        }
        """;

    private const string SharedPriceCheckBuilder = """
        #pragma warning disable TUnitWIP0001
        namespace Shop.Tests;

        public class SharedPriceCheckBuilder
        {
            [DynamicTestBuilder]
            public void Build(DynamicTestBuilderContext context)
            {
                context.AddTest(new DynamicTest<Shop.Testing.SharedPriceChecks> { TestMethod = x => x.ChecksPriceLine() });
            }
        }
        """;

    private const string InheritedPriceReportTests = """
        namespace Shop.Tests;

        [InheritsTests]
        public class InheritedPriceReportTests : Shop.Testing.PriceReportTestsBase
        {
        }
        """;

    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Sundew.ChangeAnalysis.Impact.Tool", Guid.NewGuid().ToString("N"));
    private string testFrameworkVersion = string.Empty;

    /// <summary>
    /// Gets the path of the repository the way git tells it.
    /// </summary>
    public string Path { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(this.directory);

        // The sample must not be affected by build files above the temporary directory.
        this.testFrameworkVersion = typeof(global::TUnit.Core.TestAttribute).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
        this.Write("Directory.Build.props", EmptyProject);
        this.Write("Directory.Build.targets", EmptyProject);
        this.Write("Directory.Packages.props", EmptyProject);
        this.Write(".gitignore", "bin/\nobj/\n");
        this.Write("README.md", "# Shop");
        this.Write(SolutionFileName, Solution);
        this.Write("Shop/Shop.csproj", LibraryProject);
        this.Write("Shop/IDiscountPolicy.cs", DiscountPolicyInterface);
        this.Write(DiscountPolicyPath, SeasonalDiscountPolicy);
        this.Write("Shop/NoDiscountPolicy.cs", NoDiscountPolicy);
        this.Write("Shop/PriceCalculator.cs", PriceCalculator);
        this.Write(RatesPath, Rates);
        this.Write("Shop.Reporting/Shop.Reporting.csproj", ReportingProject);
        this.Write("Shop.Reporting/PriceReport.cs", PriceReport);
        this.Write("Shop.Tests/Shop.Tests.csproj", string.Format(TestProject, this.testFrameworkVersion));
        this.Write("Shop.Tests/PriceReportTests.cs", PriceReportTests);
        await this.RunAsync("git", "init", "--initial-branch=main").ConfigureAwait(false);
        await this.RunAsync("git", "config", "user.name", "Sundew").ConfigureAwait(false);
        await this.RunAsync("git", "config", "user.email", "sundew@example.com").ConfigureAwait(false);
        await this.RunAsync("git", "config", "commit.gpgsign", "false").ConfigureAwait(false);
        await this.RunAsync("git", "config", "core.autocrlf", "false").ConfigureAwait(false);
        await this.RunAsync("git", "add", "--all").ConfigureAwait(false);
        await this.RunAsync("git", "commit", "--message", "Initial").ConfigureAwait(false);
        await this.RunAsync("git", "tag", InitialTag).ConfigureAwait(false);
        this.Path = System.IO.Path.GetFullPath((await this.RunAsync("git", "rev-parse", "--show-toplevel").ConfigureAwait(false)).Trim());
        await this.BuildAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the solution.
    /// </summary>
    /// <param name="properties">The properties of the build, each as <c>name=value</c>.</param>
    /// <returns>What the build printed.</returns>
    public Task<string> BuildAsync(params string[] properties)
    {
        return this.BuildAsync(false, properties);
    }

    /// <summary>
    /// Builds the solution from scratch, so that every project is compiled with the specified properties.
    /// </summary>
    /// <param name="properties">The properties of the build, each as <c>name=value</c>.</param>
    /// <returns>What the build printed.</returns>
    public Task<string> RebuildAsync(params string[] properties)
    {
        return this.BuildAsync(true, properties);
    }

    /// <summary>
    /// Runs the tool in the repository, the way it is run after a build.
    /// </summary>
    /// <param name="arguments">The arguments of the tool.</param>
    /// <returns>The exit code of the tool and what it printed.</returns>
    public Task<ToolResult> RunToolAsync(params string[] arguments)
    {
        return this.RunToolInAsync(this.directory, new Dictionary<string, string?>(), arguments);
    }

    /// <summary>
    /// Runs the tool in the specified directory and environment.
    /// </summary>
    /// <param name="workingDirectory">The current directory of the tool.</param>
    /// <param name="environment">The environment variables to set, and those to remove with a <c>null</c> value.</param>
    /// <param name="arguments">The arguments of the tool.</param>
    /// <returns>The exit code of the tool and what it printed.</returns>
    public Task<ToolResult> RunToolInAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] arguments)
    {
        return this.StartAsync(workingDirectory, environment, "dotnet", ["exec", GetMetadata("ToolPath"), .. arguments]);
    }

    /// <summary>
    /// Gets the path of the sample plugin assembly. Its directory also has copies of the assemblies of the tool that it references.
    /// </summary>
    /// <returns>The path.</returns>
    public string GetSamplePluginPath()
    {
        return GetMetadata("SamplePluginPath");
    }

    /// <summary>
    /// Runs the tests of the test project that the specified filter selects, the way a runner runs a line of the output of the tool.
    /// </summary>
    /// <param name="filter">The tree node filter.</param>
    /// <returns>The exit code of the test application, which is 8 when the filter selects no test, and what it printed.</returns>
    public Task<ToolResult> RunTestsAsync(string filter)
    {
        return this.RunTestApplicationAsync("--treenode-filter", filter);
    }

    /// <summary>
    /// Runs the test application of the test project with the specified arguments.
    /// </summary>
    /// <param name="arguments">The arguments of the test application.</param>
    /// <returns>The exit code of the test application and what it printed.</returns>
    public Task<ToolResult> RunTestApplicationAsync(params string[] arguments)
    {
        return this.StartAsync(this.directory, new Dictionary<string, string?>(), "dotnet", ["exec", this.GetOutputPath(TestsName, TargetFramework, TestsName + ".dll"), .. arguments]);
    }

    /// <summary>
    /// Adds a project of test code that the test project references: a base test class whose tests a test class of the test project inherits,
    /// and a class whose method a dynamic test of the test project runs.
    /// </summary>
    public void AddTestingProject()
    {
        this.Write($"{TestingName}/{TestingName}.csproj", string.Format(TestingProject, this.testFrameworkVersion));
        this.Write($"{TestingName}/PriceReportTestsBase.cs", PriceReportTestsBase);
        this.Write($"{TestingName}/SharedPriceChecks.cs", SharedPriceChecks);
        this.Write($"{TestsName}/InheritedPriceReportTests.cs", InheritedPriceReportTests);
        this.Write($"{TestsName}/SharedPriceCheckBuilder.cs", SharedPriceCheckBuilder);
        var testProjectPath = $"{TestsName}/{TestsName}.csproj";
        this.Write(testProjectPath, this.Read(testProjectPath).Replace("<ProjectReference Include=\"..\\Shop.Reporting\\Shop.Reporting.csproj\" />", "<ProjectReference Include=\"..\\Shop.Reporting\\Shop.Reporting.csproj\" />\n    <ProjectReference Include=\"..\\Shop.Testing\\Shop.Testing.csproj\" />", StringComparison.Ordinal));
    }

    /// <summary>
    /// Runs git in the repository.
    /// </summary>
    /// <param name="arguments">The arguments of git.</param>
    /// <returns>What git printed.</returns>
    public Task<string> GitAsync(params string[] arguments)
    {
        return this.RunAsync("git", arguments);
    }

    public string GetPath(string relativePath)
    {
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(this.Path.Length == 0 ? this.directory : this.Path, relativePath));
    }

    /// <summary>
    /// Gets the path of a file in the output directory of the specified project.
    /// </summary>
    /// <param name="projectName">The name of the project.</param>
    /// <param name="targetFramework">The target framework.</param>
    /// <param name="fileName">The name of the file, or nothing for the output directory itself.</param>
    /// <returns>The path.</returns>
    public string GetOutputPath(string projectName, string targetFramework, string fileName = "")
    {
        return this.GetPath(System.IO.Path.Combine(projectName, "bin", Configuration, targetFramework, fileName));
    }

    /// <summary>
    /// Gets the path of a file in the intermediate output directory of the specified project.
    /// </summary>
    /// <param name="projectName">The name of the project.</param>
    /// <param name="targetFramework">The target framework.</param>
    /// <param name="fileName">The name of the file.</param>
    /// <returns>The path.</returns>
    public string GetIntermediatePath(string projectName, string targetFramework, string fileName)
    {
        return this.GetPath(System.IO.Path.Combine(projectName, "obj", Configuration, targetFramework, fileName));
    }

    public string Read(string relativePath)
    {
        return File.ReadAllText(this.GetPath(relativePath));
    }

    public void Write(string relativePath, string text)
    {
        var path = this.GetPath(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"), Utf8);
    }

    /// <summary>
    /// Changes what the implementation of the discount policy that no test creates returns. The test of the price reaches it through its interface.
    /// </summary>
    public void ChangeDiscountPolicy()
    {
        this.Write(DiscountPolicyPath, this.Read(DiscountPolicyPath).Replace("0.9m", "0.8m", StringComparison.Ordinal));
    }

    /// <summary>
    /// Changes the constant that the tax is calculated with. The compiler replaced it by its value, so no assembly refers to it.
    /// </summary>
    public void ChangeTaxRate()
    {
        this.Write(RatesPath, this.Read(RatesPath).Replace("0.25m", "0.2m", StringComparison.Ordinal));
    }

    /// <summary>
    /// Discards what has changed in the working tree since the initial commit. What was built stays.
    /// </summary>
    /// <returns>A task for the completion.</returns>
    public async Task ResetAsync()
    {
        await this.RunAsync("git", "reset", "--hard", InitialTag).ConfigureAwait(false);
        await this.RunAsync("git", "clean", "--force", "-d").ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(this.directory))
        {
            // Git makes the files of its objects read-only, which keeps them from being deleted on Windows.
            foreach (var file in Directory.EnumerateFiles(this.directory, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(this.directory, true);
        }

        return ValueTask.CompletedTask;
    }

    private static string GetMetadata(string key)
    {
        return System.IO.Path.GetFullPath(typeof(SampleRepository).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == key).Value!);
    }

    private Task<string> BuildAsync(bool isRebuild, string[] properties)
    {
        // A compiler server that outlives the build would keep the temporary directory in use.
        string[] rebuild = isRebuild ? ["--no-incremental"] : [];
        return this.RunAsync(
            "dotnet",
            ["build", SolutionFileName, "--configuration", Configuration, "--nologo", "--verbosity", "minimal", "-p:UseSharedCompilation=false", .. rebuild, .. properties.Select(x => "-p:" + x)]);
    }

    private async Task<string> RunAsync(string fileName, params string[] arguments)
    {
        var result = await this.StartAsync(this.directory, new Dictionary<string, string?>(), fileName, arguments).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"{fileName} {string.Join(' ', arguments)} failed with exit code {result.ExitCode}:{Environment.NewLine}{result.Output}{Environment.NewLine}{result.Error}");
        }

        return result.Output;
    }

    private async Task<ToolResult> StartAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, string fileName, string[] arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // A build node that stays alive after the build would keep the temporary directory in use.
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        foreach (var (name, value) in environment)
        {
            if (value == null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        return new ToolResult(process.ExitCode, output, await error.ConfigureAwait(false));
    }
}
