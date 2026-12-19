// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildHostFixture.cs" company="Sundews">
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
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.BuildHost;
using Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

/// <summary>
/// Tests the build host of the tool as a process of its own, as the tool starts it.
/// </summary>
[ParallelLimiter<DotnetParallelLimit>]
public class BuildHostFixture
{
    private static readonly UTF8Encoding Utf8 = new(false);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Run_When_TheInputEndsOrTheHostIsShutDownDuringABuild_Then_TheHostShouldCancelTheBuildAndEnd(bool isShutDown)
    {
        using var directory = new TemporaryDirectory();
        var projectDirectory = directory.Create("Shop");
        var started = Path.Combine(directory.Path, "started.txt");
        var intermediateRoot = Path.Combine(directory.Path, "sva");
        var wait = OperatingSystem.IsWindows() ? "ping -n 300 127.0.0.1" : "sleep 300";
        File.WriteAllText(Path.Combine(directory.Path, "Directory.Build.props"), "<Project />\n");
        File.WriteAllText(Path.Combine(directory.Path, "Directory.Build.targets"), "<Project />\n");
        File.WriteAllText(Path.Combine(directory.Path, "NuGet.Config"), Release.NuGetConfig(directory.Create("feed")));
        var projectFilePath = Path.Combine(projectDirectory, "Shop.csproj");
        File.WriteAllText(projectFilePath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <Target Name="Hang" BeforeTargets="CoreCompile">
                <WriteLinesToFile File="{started}" Lines="started" />
                <Exec Command="{wait}" />
              </Target>
            </Project>

            """);
        (await DotnetCommand.RunAsync(projectDirectory, directory.Create("global"), "restore")).ExitCode.Should().Be(0);
        using var host = await StartHostAsync(projectDirectory);
        try
        {
            var globalProperties = new Dictionary<string, string>
            {
                ["Configuration"] = "Release",
                ["DesignTimeBuild"] = "true",
                ["SkipCompilerExecution"] = "true",
                ["ProvideCommandLineArgs"] = "true",
                ["BuildProjectReferences"] = "false",
                ["CustomBeforeMicrosoftCommonTargets"] = Path.Combine(GetHostDirectory(), "Sva.DesignTime.targets"),
                ["SvaIntermediateRoot"] = intermediateRoot,
            };
            await host.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Protocol.HostRequest(1, Protocol.DesignTimeBuild, new Protocol.DesignTimeBuildRequest(projectFilePath, globalProperties)), Protocol.Context.Default.HostRequest));
            await host.StandardInput.FlushAsync();
            using (var startTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
            {
                while (!File.Exists(started))
                {
                    await Task.Delay(100, startTimeout.Token);
                }
            }

            // sva shuts the host down when it was canceled, and ends without doing so when it was killed, which closes the input of the host.
            if (isShutDown)
            {
                await host.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new Protocol.HostRequest(0, Protocol.Shutdown, null), Protocol.Context.Default.HostRequest));
            }

            host.StandardInput.Close();
            using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await host.WaitForExitAsync(exitTimeout.Token);

            // Without a shutdown, the host deletes what the builds wrote for sva, which sva does otherwise.
            host.ExitCode.Should().Be(isShutDown ? 0 : 1);
            if (!isShutDown)
            {
                Directory.Exists(intermediateRoot).Should().BeFalse();
            }
        }
        finally
        {
            if (!host.HasExited)
            {
                host.Kill(true);
            }
        }
    }

    private static string GetHostDirectory()
    {
        var toolPath = Path.GetFullPath(typeof(BuildHostFixture).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "ToolPath").Value!);
        return Path.Combine(Path.GetDirectoryName(toolPath)!, "BuildHost");
    }

    private static async Task<Process> StartHostAsync(string workingDirectory)
    {
        // As the tool starts it: with the runtime configuration of the SDK that the directory chooses.
        var version = (await RunDotnetAsync(workingDirectory, "--version")).Trim();
        var sdkDirectory = (await RunDotnetAsync(workingDirectory, "--list-sdks")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.StartsWith(version + " [", StringComparison.Ordinal))
            .Select(x => Path.Combine(x[(version.Length + 2)..^1], version))
            .First();
        var startInfo = CreateStartInfo(workingDirectory);
        startInfo.RedirectStandardInput = true;
        startInfo.StandardInputEncoding = Utf8;
        foreach (var argument in new[] { "exec", "--runtimeconfig", Path.Combine(sdkDirectory, "MSBuild.runtimeconfig.json"), Path.Combine(GetHostDirectory(), "Sundew.ChangeAnalysis.BuildHost.dll"), "--msbuild-path", sdkDirectory, "--max-nodes", "1" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo)!;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var ready = await process.StandardOutput.ReadLineAsync();
        ready.Should().Contain("\"sdkVersion\"");
        return process;
    }

    private static async Task<string> RunDotnetAsync(string workingDirectory, string argument)
    {
        var startInfo = CreateStartInfo(workingDirectory);
        startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return output;
    }

    private static ProcessStartInfo CreateStartInfo(string workingDirectory)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // What dotnet run of the tests sets for the MSBuild of its SDK would make the host load that SDK.
        foreach (var variable in new[] { "MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBUILD_EXE_PATH", "MSBuildLoadMicrosoftTargetsReadOnly", "DOTNET_HOST_PATH" })
        {
            startInfo.Environment.Remove(variable);
        }

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        return startInfo;
    }
}
