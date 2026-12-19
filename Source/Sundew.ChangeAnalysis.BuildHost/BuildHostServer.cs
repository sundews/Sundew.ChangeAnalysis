// --------------------------------------------------------------------------------------------------------------------
// <copyright file="BuildHostServer.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.BuildHost;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Evaluation.Context;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;

/// <summary>
/// Answers the requests of sva with one session of MSBuild: one project collection, one evaluation context and one build, which runs the requests in parallel on its nodes.
/// </summary>
internal static class BuildHostServer
{
    /// <summary>
    /// The global property that holds the folder of sva that the design-time builds write their intermediate files to, which the host deletes when sva ended without shutting it down.
    /// </summary>
    public const string IntermediateRootProperty = "SvaIntermediateRoot";

    // How long the builds have to end once they are canceled, when sva ended without shutting the host down.
    private static readonly TimeSpan CancelTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Runs the host until a shutdown request or the end of the input.
    /// </summary>
    /// <param name="sdkDirectory">The directory of the SDK whose MSBuild was registered.</param>
    /// <param name="maximumNodes">How many nodes MSBuild may use.</param>
    /// <param name="output">The stream that the messages are written to.</param>
    /// <param name="input">The stream that the requests are read from.</param>
    /// <returns><c>true</c> when the host ended with a shutdown request, and <c>false</c> when its input ended without one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Run(string sdkDirectory, int maximumNodes, Stream output, Stream input)
    {
        var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var writeLock = new object();
        void Write(string line)
        {
            lock (writeLock)
            {
                writer.WriteLine(line);
            }
        }

        var msbuildAssembly = typeof(ProjectCollection).Assembly;
        var msbuildVersion = FileVersionInfo.GetVersionInfo(msbuildAssembly.Location).ProductVersion ?? msbuildAssembly.GetName().Version?.ToString() ?? string.Empty;
        var logger = new CollectingLogger();
        using var collection = new ProjectCollection();
        var parameters = new BuildParameters(collection)
        {
            MaxNodeCount = maximumNodes,
            EnableNodeReuse = false,
            DisableInProcNode = false,
            Loggers = [logger],
        };
        var buildManager = BuildManager.DefaultBuildManager;
        buildManager.BeginBuild(parameters);
        try
        {
            var builds = new DesignTimeBuilds(collection, EvaluationContext.Create(EvaluationContext.SharingPolicy.Shared), buildManager, logger);
            Write(JsonSerializer.Serialize(new Protocol.Ready(sdkDirectory, Path.GetFileName(Path.TrimEndingDirectorySeparator(sdkDirectory)), msbuildVersion, Environment.Version.ToString()), Protocol.Context.Default.Ready));
            var reader = new StreamReader(input, new UTF8Encoding(false));
            var running = new List<Task>();
            var intermediateRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var isShutDown = false;
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                Protocol.HostRequest? request;
                try
                {
                    request = JsonSerializer.Deserialize(line, Protocol.Context.Default.HostRequest);
                }
                catch (JsonException exception)
                {
                    Write(JsonSerializer.Serialize(new Protocol.HostResponse(0, $"The request could not be read: {exception.Message}", null), Protocol.Context.Default.HostResponse));
                    continue;
                }

                if (request == null || request.Kind == Protocol.Shutdown)
                {
                    isShutDown = true;
                    break;
                }

                if (request.DesignTimeBuild?.GlobalProperties.TryGetValue(IntermediateRootProperty, out var intermediateRoot) == true && !string.IsNullOrWhiteSpace(intermediateRoot))
                {
                    intermediateRoots.Add(intermediateRoot);
                }

                running.Add(Task.Run(() =>
                {
                    Protocol.HostResponse response;
                    try
                    {
                        response = request.Kind == Protocol.DesignTimeBuild && request.DesignTimeBuild != null
                            ? new Protocol.HostResponse(request.Id, null, builds.Run(request.DesignTimeBuild))
                            : new Protocol.HostResponse(request.Id, $"The request kind '{request.Kind}' is not known.", null);
                    }
                    catch (Exception exception)
                    {
                        response = new Protocol.HostResponse(request.Id, exception.ToString(), null);
                    }

                    Write(JsonSerializer.Serialize(response, Protocol.Context.Default.HostResponse));
                }));
            }

            // Builds that still run when sva shuts the host down, such as when it was canceled, or when its input ends without a shutdown request, such as when it was killed,
            // are waited for by nobody, so they are canceled. A build that does not end in time, such as one whose task cannot be canceled, does not keep the host and its nodes alive.
            if (running.Any(x => !x.IsCompleted))
            {
                buildManager.CancelAllSubmissions();
                if (!Task.WaitAll(running.ToArray(), CancelTimeout))
                {
                    Console.Error.WriteLine($"The builds did not end within {CancelTimeout.TotalSeconds:0} seconds of being canceled.");
                    if (!isShutDown)
                    {
                        DeleteDirectories(intermediateRoots);
                    }

                    Environment.Exit(1);
                }
            }

            // sva deletes the intermediate files when it shuts the host down, and cannot when it ended without doing so.
            if (!isShutDown)
            {
                DeleteDirectories(intermediateRoots);
            }

            return isShutDown;
        }
        finally
        {
            buildManager.EndBuild();
        }
    }

    private static void DeleteDirectories(IEnumerable<string> directories)
    {
        foreach (var directory in directories)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"'{directory}' could not be deleted: {exception.Message}");
            }
        }
    }
}
