// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SamplePackage.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

/// <summary>
/// Builds a NuGet package for a test: a manifest, assemblies compiled from sources for target frameworks, dependencies and other files.
/// Every assembly is compiled against the framework the tests run on, whatever framework folder it goes in, which is all a comparison needs.
/// </summary>
/// <param name="id">The id of the package.</param>
/// <param name="version">The version of the package.</param>
public sealed class SamplePackage(string id, string version)
{
    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
    private static readonly CSharpCompilationOptions CompilationOptions = new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    private readonly List<(string Path, byte[] Content)> files = [];
    private readonly List<(string Path, byte[] Content)> symbolFiles = [];
    private readonly List<(string? Framework, string Element)> dependencies = [];
    private readonly List<(string Framework, string Name)> frameworkReferences = [];
    private readonly List<string> metadata = [];

    /// <summary>
    /// Gets the id of the package.
    /// </summary>
    public string Id => id;

    /// <summary>
    /// Gets the version of the package.
    /// </summary>
    public string Version => version;

    /// <summary>
    /// Gets the file name of the package.
    /// </summary>
    public string FileName => $"{id}.{version}.nupkg";

    /// <summary>
    /// Compiles an assembly into the folder of a framework.
    /// </summary>
    /// <param name="framework">The short name of the framework, such as net10.0.</param>
    /// <param name="source">The source of the assembly.</param>
    /// <param name="assemblyName">The name of the assembly, the id of the package unless another one is given.</param>
    /// <param name="references">Assemblies that the source uses besides the framework, such as those of other sample packages.</param>
    /// <param name="folder">The folder of the assemblies that code compiles against: lib or ref.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithAssembly(string framework, string source, string? assemblyName = null, IEnumerable<byte[]>? references = null, string folder = "lib")
    {
        var name = assemblyName ?? id;
        this.files.Add(($"{folder}/{framework}/{name}.dll", Compile(name, source, references ?? [])));
        return this;
    }

    /// <summary>
    /// Compiles an assembly from source files into the folder of a framework, with debug information that names the files, the way a build compiles a project.
    /// </summary>
    /// <param name="framework">The short name of the framework, such as net10.0.</param>
    /// <param name="sourceFilePaths">The full paths of the source files, which are read as they are now.</param>
    /// <param name="symbols">Where the debug information goes.</param>
    /// <param name="preprocessorSymbols">The preprocessor symbols that the files are parsed with.</param>
    /// <param name="mappedRoot">A directory that the debug information names as <c>/_/</c>, the way a build on a build server writes the root of a repository, or <c>null</c>.</param>
    /// <param name="assemblyName">The name of the assembly, the id of the package unless another one is given.</param>
    /// <param name="isTool">A value indicating whether the assembly is one that a .NET tool runs with, in <c>tools/&lt;framework&gt;/any</c>, instead of one in <c>lib</c>.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithSources(string framework, IEnumerable<string> sourceFilePaths, SampleSymbols symbols = SampleSymbols.SymbolPackage, IEnumerable<string>? preprocessorSymbols = null, string? mappedRoot = null, string? assemblyName = null, bool isTool = false)
    {
        var name = assemblyName ?? id;
        var parseOptions = ParseOptions.WithPreprocessorSymbols(preprocessorSymbols ?? []);
        var syntaxTrees = sourceFilePaths.Select(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x), parseOptions, MapPath(x, mappedRoot), Encoding.UTF8)).ToArray();
        var compilation = CSharpCompilation.Create(name, syntaxTrees, FrameworkReferences, CompilationOptions);
        using var stream = new MemoryStream();
        using var symbolsStream = new MemoryStream();
        var emitOptions = new EmitOptions(debugInformationFormat: symbols == SampleSymbols.Embedded ? DebugInformationFormat.Embedded : DebugInformationFormat.PortablePdb);
        var result = compilation.Emit(stream, symbols is SampleSymbols.Embedded or SampleSymbols.None ? null : symbolsStream, options: emitOptions);
        if (!result.Success)
        {
            throw new InvalidOperationException($"The sources of {id} do not compile:{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error))}");
        }

        var assemblyPath = isTool ? $"tools/{framework}/any/{name}.dll" : $"lib/{framework}/{name}.dll";
        this.files.Add((assemblyPath, stream.ToArray()));
        switch (symbols)
        {
            case SampleSymbols.SymbolPackage:
                this.symbolFiles.Add((Path.ChangeExtension(assemblyPath, ".pdb"), symbolsStream.ToArray()));
                break;
            case SampleSymbols.Packed:
                this.files.Add((Path.ChangeExtension(assemblyPath, ".pdb"), symbolsStream.ToArray()));
                break;
        }

        return this;
    }

    /// <summary>
    /// Compiles the same assembly into the folders of several frameworks.
    /// </summary>
    /// <param name="frameworks">The short names of the frameworks.</param>
    /// <param name="source">The source of the assembly.</param>
    /// <param name="references">Assemblies that the source uses besides the framework.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithAssembly(string[] frameworks, string source, IEnumerable<byte[]>? references = null)
    {
        foreach (var framework in frameworks)
        {
            this.WithAssembly(framework, source, null, references);
        }

        return this;
    }

    /// <summary>
    /// Says that the package supports a framework without assemblies, the way NuGet does with a file named <c>_._</c>.
    /// </summary>
    /// <param name="framework">The short name of the framework.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithEmptyFramework(string framework)
    {
        return this.WithFile($"lib/{framework}/_._", string.Empty);
    }

    /// <summary>
    /// Adds a file.
    /// </summary>
    /// <param name="path">The path of the file in the package.</param>
    /// <param name="content">The content of the file.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithFile(string path, string content)
    {
        return this.WithFile(path, Encoding.UTF8.GetBytes(content));
    }

    /// <summary>
    /// Adds a file with the given bytes.
    /// </summary>
    /// <param name="path">The path of the file in the package.</param>
    /// <param name="content">The bytes of the file.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithFile(string path, byte[] content)
    {
        this.files.Add((path, content));
        return this;
    }

    /// <summary>
    /// Adds a dependency.
    /// </summary>
    /// <param name="framework">The framework of the group of the dependency, or <c>null</c> for a dependency outside of a group.</param>
    /// <param name="dependencyId">The id of the dependency.</param>
    /// <param name="versionRange">The versions that it accepts.</param>
    /// <param name="exclude">The assets that are excluded, such as Compile, or <c>null</c>.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithDependency(string? framework, string dependencyId, string versionRange, string? exclude = null)
    {
        var excludeAttribute = exclude == null ? string.Empty : $" exclude=\"{exclude}\"";
        this.dependencies.Add((framework, $"<dependency id=\"{dependencyId}\" version=\"{versionRange}\"{excludeAttribute} />"));
        return this;
    }

    /// <summary>
    /// Adds a shared framework that the package needs.
    /// </summary>
    /// <param name="framework">The framework of the group.</param>
    /// <param name="name">The name of the shared framework.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithFrameworkReference(string framework, string name)
    {
        this.frameworkReferences.Add((framework, name));
        return this;
    }

    /// <summary>
    /// Adds an element to the metadata of the manifest.
    /// </summary>
    /// <param name="element">The element, as XML.</param>
    /// <returns>This package.</returns>
    public SamplePackage WithMetadata(string element)
    {
        this.metadata.Add(element);
        return this;
    }

    /// <summary>
    /// Gets the content of an assembly of the package.
    /// </summary>
    /// <param name="framework">The short name of the framework.</param>
    /// <param name="assemblyName">The name of the assembly, the id of the package unless another one is given.</param>
    /// <returns>The content.</returns>
    public byte[] GetAssembly(string framework, string? assemblyName = null)
    {
        return this.files.Single(x => x.Path.EndsWith($"/{framework}/{assemblyName ?? id}.dll", StringComparison.Ordinal)).Content;
    }

    /// <summary>
    /// Writes the package into a directory.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="commit">The commit that the manifest names.</param>
    /// <returns>The path of the package.</returns>
    public string Write(string directory, string commit = "0123456789abcdef")
    {
        var path = Path.Combine(directory, this.FileName);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(archive, $"{id}.nuspec", Encoding.UTF8.GetBytes(this.GetManifest(commit)));
        Add(archive, "[Content_Types].xml", Encoding.UTF8.GetBytes("<Types />"));
        foreach (var (filePath, content) in this.files)
        {
            Add(archive, filePath, content);
        }

        if (this.symbolFiles.Count > 0)
        {
            using var symbolsArchive = ZipFile.Open(Path.ChangeExtension(path, ".snupkg"), ZipArchiveMode.Create);
            Add(symbolsArchive, $"{id}.nuspec", Encoding.UTF8.GetBytes(this.GetManifest(commit)));
            foreach (var (filePath, content) in this.symbolFiles)
            {
                Add(symbolsArchive, filePath, content);
            }
        }

        return path;
    }

    /// <summary>
    /// Writes the package as the global packages folder has it: extracted into a folder of its version, below one of its id, with the package file beside it.
    /// </summary>
    /// <param name="globalPackagesFolder">The global packages folder.</param>
    /// <returns>The path of the folder of the version.</returns>
    public string Extract(string globalPackagesFolder)
    {
        var versionPath = Directory.CreateDirectory(Path.Combine(globalPackagesFolder, id.ToLowerInvariant(), version.ToLowerInvariant())).FullName;
        var packagePath = this.Write(versionPath);
        ZipFile.ExtractToDirectory(packagePath, versionPath);
        File.Delete(Path.Combine(versionPath, "[Content_Types].xml"));
        File.Move(Path.Combine(versionPath, $"{id}.nuspec"), Path.Combine(versionPath, $"{id.ToLowerInvariant()}.nuspec"));
        File.WriteAllText(Path.Combine(versionPath, ".nupkg.metadata"), "{}");
        File.WriteAllText(packagePath + ".sha512", "hash");
        return versionPath;
    }

    private static string MapPath(string path, string? mappedRoot)
    {
        if (mappedRoot == null)
        {
            return path;
        }

        var relativePath = Path.GetRelativePath(mappedRoot, path).Replace('\\', '/');
        return "/_/" + relativePath;
    }

    private static void Add(ZipArchive archive, string path, byte[] content)
    {
        using var stream = archive.CreateEntry(path).Open();
        stream.Write(content);
    }

    private static byte[] Compile(string assemblyName, string source, IEnumerable<byte[]> references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, ParseOptions)],
            FrameworkReferences.AddRange(references.Select(x => (MetadataReference)MetadataReference.CreateFromImage(x))),
            CompilationOptions);
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException($"The source of {assemblyName} does not compile:{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error))}");
        }

        return stream.ToArray();
    }

    private string GetManifest(string commit)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        builder.AppendLine("<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\">");
        builder.AppendLine("  <metadata>");
        builder.AppendLine($"    <id>{SecurityElement.Escape(id)}</id>");
        builder.AppendLine($"    <version>{SecurityElement.Escape(version)}</version>");
        builder.AppendLine("    <authors>Sundews</authors>");
        builder.AppendLine($"    <repository type=\"git\" url=\"https://example.com/sample.git\" commit=\"{commit}\" />");
        foreach (var element in this.metadata)
        {
            builder.AppendLine("    " + element);
        }

        if (this.dependencies.Count > 0)
        {
            builder.AppendLine("    <dependencies>");
            foreach (var dependency in this.dependencies.Where(x => x.Framework == null))
            {
                builder.AppendLine("      " + dependency.Element);
            }

            foreach (var group in this.dependencies.Where(x => x.Framework != null).GroupBy(x => x.Framework))
            {
                builder.AppendLine($"      <group targetFramework=\"{group.Key}\">");
                foreach (var dependency in group)
                {
                    builder.AppendLine("        " + dependency.Element);
                }

                builder.AppendLine("      </group>");
            }

            builder.AppendLine("    </dependencies>");
        }

        if (this.frameworkReferences.Count > 0)
        {
            builder.AppendLine("    <frameworkReferences>");
            foreach (var group in this.frameworkReferences.GroupBy(x => x.Framework))
            {
                builder.AppendLine($"      <group targetFramework=\"{group.Key}\">");
                foreach (var (_, name) in group)
                {
                    builder.AppendLine($"        <frameworkReference name=\"{name}\" />");
                }

                builder.AppendLine("      </group>");
            }

            builder.AppendLine("    </frameworkReferences>");
        }

        builder.AppendLine("  </metadata>");
        builder.AppendLine("</package>");
        return builder.ToString();
    }
}
