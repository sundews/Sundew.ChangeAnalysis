// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TestApi.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Sundew.ChangeAnalysis.BuildOutput;
using Sundew.ChangeAnalysis.Changes;
using Sundew.ChangeAnalysis.Versioning.Sources;

/// <summary>
/// Compiles sources that are kept in memory against the framework the tests run on, and compares the public API of two of them:
/// as the assemblies of their compilations, and as the assemblies that are built from the compilations and read back.
/// </summary>
internal static class TestApi
{
    /// <summary>
    /// The name of the assembly of a source, unless another one is asked for.
    /// </summary>
    public const string AssemblyName = "Library";

    private const string TrustedPlatformAssemblies = "TRUSTED_PLATFORM_ASSEMBLIES";
    private const string CommonSource = """
        global using System;
        global using System.Collections.Generic;
        global using System.ComponentModel;
        global using System.Diagnostics;
        global using System.Diagnostics.CodeAnalysis;
        global using System.Runtime.CompilerServices;
        global using System.Runtime.InteropServices;
        global using System.Runtime.Versioning;
        global using System.Threading.Tasks;
        """;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly CSharpCompilationOptions CompilationOptions = new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true);

    // The tests compile against the assemblies of the runtime they run on, so that is where the references of a debug information file are found.
    private static readonly Lazy<ReferenceResolver> RuntimeReferences = new(() => new ReferenceResolver(((string)AppContext.GetData(TrustedPlatformAssemblies)!).Split(Path.PathSeparator).Select(x => Path.GetDirectoryName(x)!).Distinct(StringComparer.OrdinalIgnoreCase)));

    /// <summary>
    /// Gets the references to the assemblies of the framework the tests run on.
    /// </summary>
    public static ImmutableArray<MetadataReference> FrameworkReferences { get; } =
        ((string)AppContext.GetData(TrustedPlatformAssemblies)!).Split(Path.PathSeparator).Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToImmutableArray();

    /// <summary>
    /// Compares the two sources of a case as compilations, as assemblies, and through a change set: the assembly of the source after the change is built with its debug information,
    /// and the sources before and after are compiled again from what the debug information records, with the change undone for the base, as a source base does.
    /// </summary>
    /// <param name="apiCase">The case.</param>
    /// <param name="options">The options of the comparison, or <c>null</c> for the default options.</param>
    /// <returns>The findings of the three comparisons, each as the id of its rule and the id of its symbol.</returns>
    public static (IReadOnlyList<string> FromSources, IReadOnlyList<string> FromAssemblies, IReadOnlyList<string> FromChangeSet) Compare(ApiCase apiCase, ApiComparisonOptions? options = null)
    {
        var baseCompilation = Compile(apiCase.Before);
        var compilation = Compile(apiCase.After);
        return (
            Format(ApiComparer.Compare(baseCompilation.Assembly, compilation.Assembly, options)),
            Format(ApiComparer.Compare(Load(Emit(baseCompilation)), Load(Emit(compilation)), options)),
            CompareThroughChangeSet(apiCase, options));
    }

    /// <summary>
    /// Compares the two sources of a case through a change set, as a source base compares a build with the sources at its base.
    /// </summary>
    /// <param name="apiCase">The case.</param>
    /// <param name="options">The options of the comparison, or <c>null</c> for the default options.</param>
    /// <returns>The findings, each as the id of its rule and the id of its symbol.</returns>
    public static IReadOnlyList<string> CompareThroughChangeSet(ApiCase apiCase, ApiComparisonOptions? options = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sca-changeset-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var paths = new[] { apiCase.After, CommonSource }.Select((source, index) =>
            {
                var path = Path.Combine(directory, $"{AssemblyName}{index}.cs");
                File.WriteAllText(path, source.ReplaceLineEndings(), Encoding.UTF8);
                return path;
            }).ToList();
            var syntaxTrees = paths.Select(x => CSharpSyntaxTree.ParseText(SourceText.From(File.ReadAllText(x), Encoding.UTF8), ParseOptions, x));
            var compilation = CSharpCompilation.Create(AssemblyName, syntaxTrees, FrameworkReferences, CompilationOptions);
            using var assemblyStream = new MemoryStream();
            using var symbolsStream = new MemoryStream();
            var result = compilation.Emit(assemblyStream, symbolsStream, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            if (!result.Success)
            {
                throw new InvalidOperationException($"The assembly could not be built:{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics)}");
            }

            symbolsStream.Position = 0;
            var inputs = CompilationInputs.Read(symbolsStream);
            var compilations = SourceBaseComparer.Compile(AssemblyName, inputs, new ChangeSet(new ModifiedFile(paths[0], apiCase.Before.ReplaceLineEndings())), RuntimeReferences.Value);
            return Format(ApiComparer.Compare(compilations.Base.Assembly, compilations.Current.Assembly, options));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>
    /// Compiles a source. The line endings of the source are those of the files of the tests, which depend on how they were checked out.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="references">The assemblies that the source uses besides the framework.</param>
    /// <returns>The compilation.</returns>
    public static CSharpCompilation Compile(string source, string assemblyName = AssemblyName, params MetadataReference[] references)
    {
        return Compile(source, assemblyName, CompilationOptions, references);
    }

    /// <summary>
    /// Compiles a source into an assembly that has a strong name. The assembly gets the public key and no signature, which is enough to compare it.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="publicKey">The public key.</param>
    /// <returns>The compilation.</returns>
    public static CSharpCompilation CompileWithStrongName(string source, ImmutableArray<byte> publicKey)
    {
        return Compile(source, AssemblyName, CompilationOptions.WithCryptoPublicKey(publicKey).WithPublicSign(true));
    }

    /// <summary>
    /// Builds the assembly of a compilation.
    /// </summary>
    /// <param name="compilation">The compilation.</param>
    /// <returns>The assembly.</returns>
    public static byte[] Emit(CSharpCompilation compilation)
    {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException($"The assembly could not be built:{Environment.NewLine}{string.Join(Environment.NewLine, result.Diagnostics)}");
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Reads an assembly that was built, with all of its members, so that a member that became internal can be told from one that was removed.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="references">The assemblies that the assembly uses besides the framework.</param>
    /// <returns>The symbol of the assembly.</returns>
    public static IAssemblySymbol Load(byte[] assembly, params MetadataReference[] references)
    {
        return Load(assembly, MetadataImportOptions.All, references);
    }

    /// <summary>
    /// Reads an assembly that was built.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="importOptions">Which of the members of the assembly are read.</param>
    /// <param name="references">The assemblies that the assembly uses besides the framework.</param>
    /// <returns>The symbol of the assembly.</returns>
    public static IAssemblySymbol Load(byte[] assembly, MetadataImportOptions importOptions, params MetadataReference[] references)
    {
        var reference = MetadataReference.CreateFromImage(assembly);
        var compilation = CSharpCompilation.Create("Host", [], FrameworkReferences.AddRange(references).Add(reference), CompilationOptions.WithMetadataImportOptions(importOptions));
        return (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!;
    }

    public static IReadOnlyList<string> Format(ApiComparison comparison)
    {
        return comparison.Findings.Select(x => $"{x.Rule.Id} {x.SymbolId}").ToList();
    }

    private static CSharpCompilation Compile(string source, string assemblyName, CSharpCompilationOptions options, params MetadataReference[] references)
    {
        var syntaxTrees = new[] { source, CommonSource }.Select((x, index) => CSharpSyntaxTree.ParseText(x.ReplaceLineEndings(), ParseOptions, $"{assemblyName}{index}.cs"));
        var compilation = CSharpCompilation.Create(assemblyName, syntaxTrees, FrameworkReferences.AddRange(references), options);
        var errors = compilation.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"The source does not compile:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}{Environment.NewLine}{source}");
        }

        return compilation;
    }
}
