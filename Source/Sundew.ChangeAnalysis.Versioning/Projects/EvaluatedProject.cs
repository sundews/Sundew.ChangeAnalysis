// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EvaluatedProject.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Projects;

using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using NuGet.Versioning;
using Sundew.Base.Collections.Immutable;

/// <summary>
/// A project as MSBuild evaluated it: the properties of the project as a whole, and for each target framework what a build for it compiles and packs with.
/// </summary>
/// <param name="ProjectFilePath">The full path of the project file.</param>
/// <param name="Properties">The properties of the project as a whole, by their names, which MSBuild compares without case.</param>
/// <param name="Frameworks">The target frameworks, in the order the project names them, which were evaluated for a project that is packed or that a packed .NET tool brings along, and none otherwise.</param>
public sealed record EvaluatedProject(string ProjectFilePath, ImmutableDictionary<string, string> Properties, ValueArray<EvaluatedFramework> Frameworks)
{
    /// <summary>
    /// The packages whose MSBuild files make a project that references them a test project, which the SDK does not pack: they set <c>IsTestProject</c> in the props that a restore imports,
    /// which an evaluation without the extensions of a restore does not see.
    /// </summary>
    public static readonly ValueArray<string> TestPlatformPackageIds = new[]
    {
        "Microsoft.NET.Test.Sdk", "MSTest", "MSTest.TestAdapter", "NUnit3TestAdapter", "TUnit", "TUnit.Engine", "xunit", "xunit.core",
    }.ToValueArray();

    private const char ListSeparator = ';';

    /// <summary>
    /// Gets a value indicating whether the project was one of those that were asked for, and not only one that they reference.
    /// </summary>
    public bool IsGiven { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether the project references a package of <see cref="TestPlatformPackageIds"/>, which makes it a test project once it is restored.
    /// </summary>
    public bool ReferencesTestPlatform { get; init; }

    /// <summary>
    /// Gets a value indicating whether the project is a test project: it says so, or it references a package that makes it one, see <see cref="TestPlatformPackageIds"/>.
    /// </summary>
    public bool IsTestProject => this.IsTrue("IsTestProject") || this.ReferencesTestPlatform;

    /// <summary>
    /// Gets a value indicating whether the project is packed into a package: <c>IsPackable</c> is <c>true</c>, which the SDK makes it by default, and a test project is not.
    /// The SDK makes a test project not packable unless it says otherwise, which an evaluation cannot tell from the default, so a test project that sets <c>IsPackable</c> to <c>true</c> is taken to be not packed as well.
    /// </summary>
    public bool IsPackable => this.IsTrue("IsPackable") && !this.IsTestProject;

    /// <summary>
    /// Gets a value indicating whether the project is packed as a .NET tool.
    /// </summary>
    public bool IsTool => this.IsTrue("PackAsTool");

    /// <summary>
    /// Gets the id of the package of the project, which is its assembly name unless it says otherwise.
    /// </summary>
    public string PackageId => this.GetProperty("PackageId") ?? this.AssemblyName;

    /// <summary>
    /// Gets the name of the assembly of the project, which is the name of the project file unless it says otherwise.
    /// </summary>
    public string AssemblyName => this.GetProperty("AssemblyName") ?? Path.GetFileNameWithoutExtension(this.ProjectFilePath);

    /// <summary>
    /// Gets the version that the project declares, read as leniently as NuGet reads a version of two parts, such as <c>18.0</c> for 18.0.0, or <c>null</c> when it is not a version.
    /// </summary>
    public NuGetVersion? Version => NuGetVersion.TryParse(this.GetProperty("PackageVersion") ?? this.GetProperty("Version") ?? string.Empty, out var version) ? version : null;

    /// <summary>
    /// Gets the target frameworks, as the project names them: those of <c>TargetFrameworks</c>, or the one of <c>TargetFramework</c>.
    /// </summary>
    public ValueArray<string> TargetFrameworks => (this.GetProperty("TargetFrameworks") ?? this.GetProperty("TargetFramework") ?? string.Empty)
        .Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToValueArray();

    /// <summary>
    /// Gets a value indicating whether the project has more than one target framework, so that each of them is evaluated on its own.
    /// </summary>
    public bool IsMultiTargeting => this.GetProperty("TargetFrameworks") != null;

    /// <summary>
    /// Gets the project as it was evaluated as a whole when that is also its evaluation for its only target framework, until <see cref="Frameworks"/> has it.
    /// </summary>
    internal EvaluatedFramework? WholeFramework { get; init; }

    /// <summary>
    /// Gets a property of the project as a whole.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <returns>The value, or <c>null</c> when it is empty.</returns>
    public string? GetProperty(string name)
    {
        return this.Properties.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>
    /// Gets a value indicating whether a property of the project as a whole is <c>true</c>, as MSBuild reads a condition.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <returns><c>true</c> when the value is <c>true</c>.</returns>
    public bool IsTrue(string name)
    {
        return string.Equals(this.GetProperty(name), bool.TrueString, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gives the path of the project file.
    /// </summary>
    /// <returns>The path.</returns>
    public override string ToString()
    {
        return this.ProjectFilePath;
    }
}
