// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SampleRepository.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.IO;
using System.Linq;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Packaging;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// A folder with the layout of a repository and a project, from whose files packages are built.
/// </summary>
internal sealed class SampleRepository : IDisposable
{
    private readonly TemporaryDirectory directory = new();

    public SampleRepository()
    {
        this.Root = this.directory.Create("repository");
        Directory.CreateDirectory(Path.Combine(this.Root, ".git"));
        this.Write("Shop/Shop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
    }

    public string Root { get; }

    public SourceComparisonOptions Options => new(this.Root);

    public string GetPath(string relativePath)
    {
        return Path.GetFullPath(Path.Combine(this.Root, relativePath));
    }

    public string Write(string relativePath, string text)
    {
        var path = this.GetPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public Package Build(string version, params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            this.Write(path, text);
        }

        return this.Build(version, SampleSymbols.SymbolPackage, false, ("net10.0", []));
    }

    public Package BuildFor(string version, params (string Framework, string[] Symbols)[] frameworks)
    {
        return this.Build(version, SampleSymbols.SymbolPackage, false, frameworks);
    }

    public (FileChange Change, Package Package) Change(string relativePath, string oldText, string text, string version = "1.0.1", SampleSymbols symbols = SampleSymbols.SymbolPackage, bool isMapped = false)
    {
        var path = this.Write(relativePath, text);
        return (new ModifiedFile(path, oldText), this.Build(version, symbols, isMapped, ("net10.0", [])));
    }

    public Package Read(SamplePackage package)
    {
        var packagePath = package.Write(this.directory.Create("packages-" + package.Version + "-" + Guid.NewGuid().ToString("N")));
        return PackageReader.ReadPackage(packagePath).Value!;
    }

    public string CreateLink()
    {
        // A symbolic link to the root, which a system that does not allow them to be created cannot test.
        var linkPath = Path.Combine(Path.GetDirectoryName(this.Root)!, "link-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateSymbolicLink(linkPath, this.Root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Skip.Test($"A symbolic link cannot be created: {exception.Message}");
        }

        return linkPath;
    }

    public void Dispose()
    {
        this.directory.Dispose();
    }

    private Package Build(string version, SampleSymbols symbols, bool isMapped, params (string Framework, string[] Symbols)[] frameworks)
    {
        var sources = Directory.GetFiles(Path.Combine(this.Root, "Shop"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        var package = new SamplePackage("Shop", version);
        foreach (var (framework, preprocessorSymbols) in frameworks)
        {
            package.WithSources(framework, sources, symbols, preprocessorSymbols, isMapped ? this.Root : null);
        }

        var packagePath = package.Write(this.directory.Create("packages-" + version + "-" + Guid.NewGuid().ToString("N")));
        return PackageReader.ReadPackage(packagePath).Value!;
    }
}
