// --------------------------------------------------------------------------------------------------------------------
// <copyright file="Protocol.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

// The messages between sva and its build host, one JSON object on each line: the host writes Ready first, then a HostResponse for each HostRequest, with the id of the request.
// Requests run at the same time, so the responses come in the order they are done. The file is shared by the host and sva.
namespace Sundew.ChangeAnalysis.BuildHost;

using System.Collections.Generic;
using System.Text.Json.Serialization;

/// <summary>
/// The messages between sva and its build host, and the kinds of requests.
/// </summary>
internal static partial class Protocol
{
    /// <summary>
    /// A design-time build of a project for each of its target frameworks, see <see cref="DesignTimeBuildRequest"/>.
    /// </summary>
    public const string DesignTimeBuild = "designTimeBuild";

    /// <summary>
    /// Ends the session of MSBuild and the host.
    /// </summary>
    public const string Shutdown = "shutdown";

    /// <summary>
    /// What the host writes first, once MSBuild is loaded.
    /// </summary>
    /// <param name="SdkDirectory">The directory of the SDK whose MSBuild runs.</param>
    /// <param name="SdkVersion">The version of the SDK.</param>
    /// <param name="MSBuildVersion">The file version of the MSBuild that runs.</param>
    /// <param name="RuntimeVersion">The version of the runtime that the host runs on.</param>
    internal sealed record Ready(string SdkDirectory, string SdkVersion, string MSBuildVersion, string RuntimeVersion);

    /// <summary>
    /// A request to the host.
    /// </summary>
    /// <param name="Id">The id that the response carries.</param>
    /// <param name="Kind">The kind, see <see cref="DesignTimeBuild"/> and <see cref="Shutdown"/>.</param>
    /// <param name="DesignTimeBuild">The design-time build, for that kind.</param>
    internal sealed record HostRequest(int Id, string Kind, DesignTimeBuildRequest? DesignTimeBuild);

    /// <summary>
    /// A design-time build of a project: the target <c>Compile</c> for each target framework, with the global properties that make it give the arguments of the compiler without running it.
    /// </summary>
    /// <param name="ProjectFilePath">The full path of the project file.</param>
    /// <param name="GlobalProperties">The global properties.</param>
    internal sealed record DesignTimeBuildRequest(string ProjectFilePath, Dictionary<string, string> GlobalProperties);

    /// <summary>
    /// The response to a request.
    /// </summary>
    /// <param name="Id">The id of the request.</param>
    /// <param name="Error">Why the request failed, such as an exception of the host, or <c>null</c>.</param>
    /// <param name="DesignTimeBuild">The result of a design-time build, or <c>null</c>.</param>
    internal sealed record HostResponse(int Id, string? Error, DesignTimeBuildResponse? DesignTimeBuild);

    /// <summary>
    /// The result of a design-time build of a project.
    /// </summary>
    /// <param name="ProjectAssetsFile">The path of the assets file that a restore writes, as the project evaluates it, or <c>null</c>.</param>
    /// <param name="IsRestored">Whether the assets file exists. Without it nothing is built.</param>
    /// <param name="Frameworks">The result of each target framework.</param>
    /// <param name="Errors">The errors of the evaluation of the project as a whole.</param>
    /// <param name="Language">The language of the project, as MSBuild names it, such as C#, VB or F#, or <c>null</c> when it is not known. Only a C# project is built: one of another language is evaluated,
    /// and its frameworks have no compiler arguments.</param>
    internal sealed record DesignTimeBuildResponse(string? ProjectAssetsFile, bool IsRestored, DesignTimeTargetResult[] Frameworks, string[] Errors, string? Language);

    /// <summary>
    /// The result of the design-time build of a target framework of a project.
    /// </summary>
    /// <param name="TargetFramework">The target framework, as the project names it.</param>
    /// <param name="Succeeded">Whether the build succeeded.</param>
    /// <param name="Errors">The errors that MSBuild logged.</param>
    /// <param name="ProjectDirectory">The directory of the project.</param>
    /// <param name="AssemblyName">The name of the assembly.</param>
    /// <param name="TargetPath">The full path of the assembly that a build writes.</param>
    /// <param name="TargetRefPath">The full path of the reference assembly that a build writes, or <c>null</c> when it writes none.</param>
    /// <param name="CscCommandLineArgs">The arguments of the compiler.</param>
    /// <param name="ProjectReferences">The full paths of the projects that the project references, with those that it only references as analyzers.</param>
    /// <param name="PackageReferences">The versions of the packages that the project references, by their ids, as the project gives them to a restore.</param>
    /// <param name="MarkupErrors">What the markup compiler of WPF reported when it failed, which does not fail the build: the arguments then lack sources that it generates.</param>
    /// <param name="CompilerVersion">The assembly version of the compiler that a build runs, or <c>null</c> when it is not known.</param>
    internal sealed record DesignTimeTargetResult(
        string TargetFramework,
        bool Succeeded,
        string[] Errors,
        string ProjectDirectory,
        string AssemblyName,
        string TargetPath,
        string? TargetRefPath,
        string[] CscCommandLineArgs,
        string[] ProjectReferences,
        Dictionary<string, string> PackageReferences,
        string[] MarkupErrors,
        string? CompilerVersion);

    /// <summary>
    /// The serialization of the messages, without reflection.
    /// </summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(Ready))]
    [JsonSerializable(typeof(HostRequest))]
    [JsonSerializable(typeof(HostResponse))]
    internal sealed partial class Context : JsonSerializerContext;
}
