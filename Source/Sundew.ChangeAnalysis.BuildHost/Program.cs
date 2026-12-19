// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Program.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildHost;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Build.Locator;

/// <summary>
/// The build host of sva: registers the MSBuild of the SDK it is given, then answers the requests of sva on its standard input on its standard output, one JSON object on each line.
/// No type of Microsoft.Build may be touched in this class, because it runs before MSBuildLocator has registered the SDK, which is what loads them.
/// </summary>
internal static class Program
{
    private const int Succeeded = 0;
    private const int Abandoned = 1;
    private const int Failed = 2;

    /// <summary>
    /// Runs the host.
    /// </summary>
    /// <param name="args">The arguments: <c>--msbuild-path &lt;directory of the SDK&gt;</c> and <c>--max-nodes &lt;number&gt;</c>.</param>
    /// <returns>Zero when the host ended with a shutdown request, one when its input ended without one, and two when it could not start.</returns>
    public static int Main(string[] args)
    {
        // The standard output is the protocol. What MSBuild or a task writes to the console goes to the standard error, so that it cannot break a message.
        var protocolStream = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        string? sdkDirectory = null;
        var maximumNodes = 1;
        for (var index = 0; index < args.Length - 1; index += 2)
        {
            switch (args[index])
            {
                case "--msbuild-path":
                    sdkDirectory = args[index + 1];
                    break;
                case "--max-nodes" when int.TryParse(args[index + 1], out var nodes):
                    maximumNodes = Math.Max(1, nodes);
                    break;
            }
        }

        if (sdkDirectory == null || !Directory.Exists(sdkDirectory))
        {
            Console.Error.WriteLine($"The directory of the SDK '{sdkDirectory}' does not exist. Give it with --msbuild-path.");
            return Failed;
        }

        // MSBuild needs the runtime it was built for, or a newer one.
        if (GetRuntimeMajor(sdkDirectory) is { } runtimeMajor && Environment.Version.Major < runtimeMajor)
        {
            Console.Error.WriteLine($"The MSBuild of the SDK in '{sdkDirectory}' needs .NET {runtimeMajor} or later, and the build host runs on .NET {Environment.Version}.");
            return Failed;
        }

        MSBuildLocator.RegisterMSBuildPath(sdkDirectory);
        return BuildHostServer.Run(sdkDirectory, maximumNodes, protocolStream, Console.OpenStandardInput()) ? Succeeded : Abandoned;
    }

    private static int? GetRuntimeMajor(string sdkDirectory)
    {
        var path = Path.Combine(sdkDirectory, "MSBuild.runtimeconfig.json");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var version = document.RootElement.GetProperty("runtimeOptions").GetProperty("framework").GetProperty("version").GetString();
            return Version.TryParse(version?.Split('-')[0], out var parsed) ? parsed.Major : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}
