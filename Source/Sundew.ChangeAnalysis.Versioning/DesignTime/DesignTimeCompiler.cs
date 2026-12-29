// --------------------------------------------------------------------------------------------------------------------
// <copyright file="DesignTimeCompiler.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Sundew.Base;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Compiles the target frameworks of projects in memory from the compiler arguments of their design-time builds, as the compiler would compile them, with their source generators,
/// and gives the metadata of the assemblies whose public API is compared. Nothing is written.
/// A project of the repository that another one references is not built yet, so its assembly is not there: its compilation takes its place, and a source generator of the repository is
/// compiled and loaded from memory. Analyzers that are not source generators do not change the API, and are not run, and neither are source generators that the compiler of the build does not run.
/// The type helper that the markup compiler of WPF generates for XAML is left out unless it is kept, see <see cref="XamlTypeHelper"/>.
/// </summary>
public sealed class DesignTimeCompiler
{
    private const int MaximumErrorsInReason = 3;
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly EmitOptions MetadataOnly = new(metadataOnly: true);
    private static readonly string CompilerAssemblyName = typeof(Compilation).Assembly.GetName().Name!;
    private static readonly string[] GeneratorFailureIds = ["CS8784", "CS8785"];

    private readonly Dictionary<string, DesignTimeUnit> unitsByOutput = new(PathComparer);
    private readonly ConcurrentDictionary<DesignTimeUnit, Lazy<Task<CompiledUnit>>> compiledUnits = new();
    private readonly ConcurrentDictionary<DesignTimeUnit, Lazy<Task<GeneratorSet>>> projectGenerators = new();
    private readonly ConcurrentDictionary<DesignTimeUnit, Lazy<Task<byte[]?>>> fullImages = new();
    private readonly ConcurrentDictionary<DesignTimeUnit, Lazy<Task<MetadataImage>>> metadataImages = new();
    private readonly ConcurrentDictionary<string, Lazy<GeneratorSet>> fileGenerators = new(PathComparer);
    private readonly ConcurrentDictionary<string, Lazy<AnalyzerConfig?>> analyzerConfigs = new(PathComparer);
    private readonly MetadataReferenceCache references = new();
    private readonly AnalyzerAssemblyLoader analyzerLoader = new();
    private readonly Func<DesignTimeUnit, bool> keepsXamlTypeHelper;
    private readonly CancellationToken cancellationToken;

    private DesignTimeCompiler(IEnumerable<DesignTimeUnit> units, Func<DesignTimeUnit, bool> keepsXamlTypeHelper, CancellationToken cancellationToken)
    {
        this.keepsXamlTypeHelper = keepsXamlTypeHelper;
        this.cancellationToken = cancellationToken;

        // Other projects reference a project by its reference assembly, or by its assembly when it writes none, and load a source generator of it from its assembly.
        foreach (var unit in units)
        {
            this.unitsByOutput.TryAdd(Path.GetFullPath(unit.TargetPath), unit);
            if (unit.TargetRefPath != null)
            {
                this.unitsByOutput.TryAdd(Path.GetFullPath(unit.TargetRefPath), unit);
            }
        }
    }

    /// <summary>
    /// Compiles the target frameworks of projects and gives the metadata of those whose API is wanted.
    /// </summary>
    /// <param name="units">The target frameworks of the projects, with those of the projects that they reference, also as analyzers.</param>
    /// <param name="apiUnits">The target frameworks whose assemblies are wanted, which are among <paramref name="units"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The assembly of each target framework of <paramref name="apiUnits"/>, in their order, or why it could not be compiled.</returns>
    public static Task<ValueArray<UnitApi>> CompileAsync(IReadOnlyList<DesignTimeUnit> units, IReadOnlyList<DesignTimeUnit> apiUnits, CancellationToken cancellationToken = default)
    {
        return CompileAsync(units, apiUnits, _ => false, cancellationToken);
    }

    /// <summary>
    /// Compiles the target frameworks of projects and gives the metadata of those whose API is wanted.
    /// </summary>
    /// <param name="units">The target frameworks of the projects, with those of the projects that they reference, also as analyzers.</param>
    /// <param name="apiUnits">The target frameworks whose assemblies are wanted, which are among <paramref name="units"/>.</param>
    /// <param name="keepsXamlTypeHelper">Whether the assembly of a target framework has the type helper that the markup compiler of WPF generates for XAML, which a design-time build generates
    /// more often than a build, see <see cref="XamlTypeHelper"/>. It is left out of the target frameworks for which this gives <c>false</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The assembly of each target framework of <paramref name="apiUnits"/>, in their order, or why it could not be compiled.</returns>
    public static async Task<ValueArray<UnitApi>> CompileAsync(IReadOnlyList<DesignTimeUnit> units, IReadOnlyList<DesignTimeUnit> apiUnits, Func<DesignTimeUnit, bool> keepsXamlTypeHelper, CancellationToken cancellationToken = default)
    {
        var compiler = new DesignTimeCompiler(units.Concat(apiUnits), keepsXamlTypeHelper, cancellationToken);
        var results = await Task.WhenAll(apiUnits.Select(compiler.GetApiAsync)).ConfigureAwait(false);
        return results.ToValueArray();
    }

    /// <summary>
    /// Compiles the projects of the repository that target frameworks reference, also through others, and gives the metadata of their assemblies,
    /// for a task of a build that reads the assemblies of the projects that a project references, such as the markup compiler of WPF.
    /// </summary>
    /// <param name="units">The target frameworks of the projects, with those of the projects that they reference, also as analyzers.</param>
    /// <param name="referencingUnits">The target frameworks whose references are wanted, which are not compiled.</param>
    /// <param name="keepsXamlTypeHelper">Whether the assembly of a target framework has the type helper of WPF, see <see cref="CompileAsync(IReadOnlyList{DesignTimeUnit}, IReadOnlyList{DesignTimeUnit}, Func{DesignTimeUnit, bool}, CancellationToken)"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The metadata of each target framework that is referenced. One that could not be compiled is left out.</returns>
    public static async Task<ValueArray<(DesignTimeUnit Unit, ImmutableArray<byte> Image)>> CompileReferencesAsync(IReadOnlyList<DesignTimeUnit> units, IReadOnlyList<DesignTimeUnit> referencingUnits, Func<DesignTimeUnit, bool> keepsXamlTypeHelper, CancellationToken cancellationToken = default)
    {
        var compiler = new DesignTimeCompiler(units, keepsXamlTypeHelper, cancellationToken);
        var referencedUnits = referencingUnits.SelectMany(compiler.GetReferencedUnits).Distinct().ToList();
        var images = await Task.WhenAll(referencedUnits.Select(async x => (Unit: x, (await compiler.GetMetadataImageAsync(x).ConfigureAwait(false)).Image))).ConfigureAwait(false);
        return images.Where(x => !x.Image.IsDefault).ToValueArray();
    }

    private static string Describe(IEnumerable<Diagnostic> errors)
    {
        return Describe(errors.Select(x => x.ToString()));
    }

    private static string Describe(IEnumerable<string> errors)
    {
        var list = errors.ToList();
        var shown = string.Join("; ", list.Take(MaximumErrorsInReason));
        return list.Count > MaximumErrorsInReason ? $"{shown} and {list.Count - MaximumErrorsInReason} more" : shown;
    }

    private static CSharpCompilation WithoutWarningsAsErrors(CSharpCompilation compilation)
    {
        // Warnings that the project makes errors, such as of missing documentation comments, do not change the API.
        var options = compilation.Options;
        return compilation.WithOptions(options
            .WithGeneralDiagnosticOption(ReportDiagnostic.Default)
            .WithSpecificDiagnosticOptions(options.SpecificDiagnosticOptions.Where(x => x.Value != ReportDiagnostic.Error).ToImmutableDictionary()));
    }

    private static Version? GetReferencedCompilerVersion(Stream image)
    {
        // The compiler looks at the references of the assembly of the generator itself, and only at this one.
        try
        {
            using var peReader = new PEReader(image, PEStreamOptions.LeaveOpen);
            if (!peReader.HasMetadata)
            {
                return null;
            }

            var metadata = peReader.GetMetadataReader();
            return metadata.AssemblyReferences.Select(metadata.GetAssemblyReference).Where(x => metadata.StringComparer.Equals(x.Name, CompilerAssemblyName, ignoreCase: true)).Select(x => x.Version).Max();
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static R<ImmutableArray<ISourceGenerator>, string> CreateGenerators(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return R.Error($"its types could not be loaded: {exception.LoaderExceptions.FirstOrDefault(x => x != null)?.Message ?? exception.Message}");
        }

        var generators = ImmutableArray.CreateBuilder<ISourceGenerator>();
        foreach (var type in types.Where(x => x is { IsAbstract: false, IsClass: true }))
        {
            if (type.GetCustomAttribute<GeneratorAttribute>(false) is not { } attribute || !attribute.Languages.Contains(LanguageNames.CSharp))
            {
                continue;
            }

            try
            {
                switch (Activator.CreateInstance(type))
                {
                    case IIncrementalGenerator incrementalGenerator:
                        generators.Add(incrementalGenerator.AsSourceGenerator());
                        break;
                    case ISourceGenerator sourceGenerator:
                        generators.Add(sourceGenerator);
                        break;
                }
            }
            catch (Exception exception) when (exception is TargetInvocationException or MissingMethodException or TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                return R.Error($"the generator {type.FullName} could not be created: {exception.InnerException?.Message ?? exception.Message}");
            }
        }

        return R.Success(generators.ToImmutable());
    }

    private static AnalyzerConfig? ReadAnalyzerConfig(string path)
    {
        try
        {
            return AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(path)), path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<UnitApi> GetApiAsync(DesignTimeUnit unit)
    {
        var compiled = await this.GetCompiledAsync(unit).ConfigureAwait(false);
        var skippedGenerators = await this.GetSkippedGeneratorsAsync(unit).ConfigureAwait(false);
        if (compiled.Failure != null || compiled.Compilation == null)
        {
            return new UnitApi.NotPredicted(unit, compiled.Failure ?? "it could not be compiled") { SkippedGenerators = skippedGenerators };
        }

        var image = await this.GetMetadataImageAsync(unit).ConfigureAwait(false);
        if (image.Image.IsDefault)
        {
            return new UnitApi.NotPredicted(unit, $"the compiler reports errors: {image.Errors}") { SkippedGenerators = skippedGenerators };
        }

        // The projects that it references are not built, so their metadata goes with it, which the types of its API that come from them are read from.
        // One that has errors is left out: the build would fail on it.
        var references = new List<PackageAssembly>();
        var visited = new HashSet<DesignTimeUnit> { unit };
        var queue = new Queue<DesignTimeUnit>(compiled.Siblings);
        while (queue.TryDequeue(out var sibling))
        {
            if (!visited.Add(sibling))
            {
                continue;
            }

            if ((await this.GetMetadataImageAsync(sibling).ConfigureAwait(false)).Image is { IsDefault: false } siblingImage)
            {
                references.Add(new PackageAssembly($"{sibling.AssemblyName}.dll", siblingImage));
            }

            foreach (var next in (await this.GetCompiledAsync(sibling).ConfigureAwait(false)).Siblings)
            {
                queue.Enqueue(next);
            }
        }

        return new UnitApi.Predicted(unit, image.Image, compiled.Generators) { References = references.ToValueArray(), SkippedGenerators = skippedGenerators };
    }

    private async Task<ValueArray<string>> GetSkippedGeneratorsAsync(DesignTimeUnit unit)
    {
        // Also those of the projects that it references and of the source generators that it runs, whose sources it can depend on.
        var skippedGenerators = new List<string>();
        var visited = new HashSet<DesignTimeUnit>();
        var queue = new Queue<DesignTimeUnit>([unit]);
        while (queue.TryDequeue(out var next))
        {
            if (!visited.Add(next))
            {
                continue;
            }

            var compiled = await this.GetCompiledAsync(next).ConfigureAwait(false);
            skippedGenerators.AddRange(compiled.SkippedGenerators);
            foreach (var dependency in compiled.Siblings.Concat(compiled.GeneratorUnits))
            {
                queue.Enqueue(dependency);
            }
        }

        return skippedGenerators.Distinct(StringComparer.Ordinal).ToValueArray();
    }

    private IEnumerable<DesignTimeUnit> GetReferencedUnits(DesignTimeUnit unit)
    {
        // The arguments also have the projects that are referenced through others.
        return CSharpCommandLineParser.Default.Parse(unit.CommandLineArguments, unit.ProjectDirectory, sdkDirectory: null).MetadataReferences
            .Select(x => this.unitsByOutput.GetValueOrDefault(Path.GetFullPath(x.Reference, unit.ProjectDirectory)))
            .OfType<DesignTimeUnit>()
            .Where(x => x != unit);
    }

    private Task<MetadataImage> GetMetadataImageAsync(DesignTimeUnit unit)
    {
        return this.metadataImages.GetOrAdd(unit, x => new Lazy<Task<MetadataImage>>(async () =>
        {
            var compiled = await this.GetCompiledAsync(x).ConfigureAwait(false);
            if (compiled.Compilation == null)
            {
                return new MetadataImage(default, compiled.Failure);
            }

            // The metadata with the private members, as the assemblies of a package have them, which some rules need, such as the fields of a struct.
            using var stream = new MemoryStream();
            var result = WithoutWarningsAsErrors(compiled.Compilation).Emit(stream, options: MetadataOnly, cancellationToken: this.cancellationToken);
            return result.Success
                ? new MetadataImage(ImmutableArray.Create(stream.ToArray()), null)
                : new MetadataImage(default, Describe(result.Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error)));
        })).Value;
    }

    private Task<CompiledUnit> GetCompiledAsync(DesignTimeUnit unit)
    {
        return this.compiledUnits.GetOrAdd(unit, x => new Lazy<Task<CompiledUnit>>(() => Task.Run(() => this.CompileAsync(x), this.cancellationToken))).Value;
    }

    private async Task<CompiledUnit> CompileAsync(DesignTimeUnit unit)
    {
        var siblings = new List<DesignTimeUnit>();
        var generatorUnits = new List<DesignTimeUnit>();
        var skippedGenerators = new List<string>();
        CompiledUnit Fail(string reason) => new(unit, null, reason, ValueArray<string>.Empty, ValueArray<string>.Empty, siblings.ToValueArray()) { GeneratorUnits = generatorUnits.ToValueArray(), SkippedGenerators = skippedGenerators.ToValueArray() };

        // A build compiles a project of another language with its own compiler, and a project that compiles nothing, such as one that only orders the build, has no arguments.
        if (!string.Equals(unit.Language, DesignTimeUnit.CSharp, StringComparison.OrdinalIgnoreCase))
        {
            return Fail($"it is a {unit.Language} project, and only C# projects are compiled");
        }

        if (unit.CommandLineArguments.Count == 0)
        {
            return Fail("MSBuild gave no compiler arguments for it, as for a project that compiles nothing");
        }

        // Without what the markup compiler generates, such as InitializeComponent, the classes of the XAML are not those of a build.
        if (unit.MarkupErrors.Count > 0)
        {
            return Fail($"its XAML could not be compiled: {Describe(unit.MarkupErrors)}");
        }

        var arguments = CSharpCommandLineParser.Default.Parse(unit.CommandLineArguments, unit.ProjectDirectory, sdkDirectory: null);
        if (arguments.Errors.Where(x => x.Severity == DiagnosticSeverity.Error).ToList() is { Count: > 0 } argumentErrors)
        {
            return Fail($"its compiler arguments have errors: {Describe(argumentErrors)}");
        }

        // A reference to a project of the repository is its compilation, since the project is not built yet.
        var metadataReferences = new List<MetadataReference>();
        var referencePaths = new List<string>();
        foreach (var reference in arguments.MetadataReferences)
        {
            var path = Path.GetFullPath(reference.Reference, unit.ProjectDirectory);
            if (this.unitsByOutput.TryGetValue(path, out var sibling) && sibling != unit)
            {
                siblings.Add(sibling);
                var compiledSibling = await this.GetCompiledAsync(sibling).ConfigureAwait(false);
                if (compiledSibling.Compilation == null || compiledSibling.Failure != null)
                {
                    return Fail($"it references {sibling}, which could not be compiled: {compiledSibling.Failure}");
                }

                metadataReferences.Add(compiledSibling.Compilation.ToMetadataReference(reference.Properties.Aliases, reference.Properties.EmbedInteropTypes));
            }
            else if (File.Exists(path))
            {
                metadataReferences.Add(this.references.Get(path, reference.Properties));
                referencePaths.Add(path);
            }
            else
            {
                return Fail($"its reference '{path}' does not exist and is not built by a project that was evaluated");
            }
        }

        List<SyntaxTree> trees;
        try
        {
            var keepsXamlTypeHelper = this.keepsXamlTypeHelper(unit);
            trees = arguments.SourceFiles.Where(x => keepsXamlTypeHelper || !string.Equals(Path.GetFileName(x.Path), XamlTypeHelper.FileName, StringComparison.OrdinalIgnoreCase)).AsParallel().AsOrdered().WithCancellation(this.cancellationToken).Select(file =>
            {
                using var stream = File.OpenRead(file.Path);
                var text = SourceText.From(stream, arguments.Encoding, arguments.ChecksumAlgorithm);
                return CSharpSyntaxTree.ParseText(text, arguments.ParseOptions, file.Path, this.cancellationToken);
            }).ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException || exception is AggregateException { InnerException: IOException or UnauthorizedAccessException })
        {
            return Fail($"a source file could not be read: {(exception.InnerException ?? exception).Message}");
        }

        var options = arguments.CompilationOptions
            .WithStrongNameProvider(new DesktopStrongNameProvider(arguments.KeyFileSearchPaths))
            .WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default);
        var compilation = CSharpCompilation.Create(arguments.CompilationName ?? unit.AssemblyName, trees, metadataReferences, options);

        // The source generators of the analyzers, from the projects of the repository or from files.
        var generators = new List<ISourceGenerator>();
        foreach (var analyzer in arguments.AnalyzerReferences)
        {
            var path = Path.GetFullPath(analyzer.FilePath, unit.ProjectDirectory);
            GeneratorSet set;
            if (this.unitsByOutput.TryGetValue(path, out var generatorUnit) && generatorUnit != unit)
            {
                generatorUnits.Add(generatorUnit);
                set = await this.GetProjectGeneratorsAsync(generatorUnit).ConfigureAwait(false);
            }
            else if (File.Exists(path))
            {
                set = this.fileGenerators.GetOrAdd(path, x => new Lazy<GeneratorSet>(() => this.LoadGenerators(x))).Value;
            }
            else
            {
                return Fail($"its analyzer '{path}' does not exist and is not built by a project that was evaluated");
            }

            // The compiler of the build only warns about a generator that was built for a newer compiler, and goes on without it, also when the compiler of sva is new enough to run it.
            if (unit.CompilerVersion != null && set.CompilerVersion > unit.CompilerVersion)
            {
                if (set.Failure != null || !set.Generators.IsEmpty)
                {
                    skippedGenerators.Add($"The source generators of {generatorUnit?.ToString() ?? $"'{path}'"} were built for the compiler {set.CompilerVersion}, which is newer than the one of the build, {unit.CompilerVersion}, so the build does not run them (CS9057) and neither does the prediction.");
                }

                continue;
            }

            if (set.Failure != null)
            {
                return Fail(set.Failure);
            }

            generators.AddRange(set.Generators);
        }

        var generatorNames = ValueArray<string>.Empty;
        if (generators.Count > 0)
        {
            var configs = new List<AnalyzerConfig>();
            foreach (var configPath in arguments.AnalyzerConfigPaths)
            {
                if (this.analyzerConfigs.GetOrAdd(Path.GetFullPath(configPath, unit.ProjectDirectory), x => new Lazy<AnalyzerConfig?>(() => ReadAnalyzerConfig(x))).Value is not { } config)
                {
                    return Fail($"its analyzer config file '{configPath}' could not be read");
                }

                configs.Add(config);
            }

            var additionalTexts = arguments.AdditionalFiles.Select(x => (AdditionalText)new AdditionalFileText(x.Path)).ToImmutableArray();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generators, additionalTexts, arguments.ParseOptions, new EditorConfigOptionsProvider(AnalyzerConfigSet.Create(configs)));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics, this.cancellationToken);
            var runResults = driver.GetRunResult().Results;
            if (runResults.FirstOrDefault(x => x.Exception != null) is { Exception: { } exception } failed)
            {
                return Fail($"the source generator {failed.Generator.GetGeneratorType().FullName} failed: {exception.GetType().Name}: {exception.Message}");
            }

            var generatorErrors = diagnostics.Concat(runResults.SelectMany(x => x.Diagnostics)).Where(x => x.Severity == DiagnosticSeverity.Error || GeneratorFailureIds.Contains(x.Id)).Distinct().ToList();
            if (generatorErrors.Count > 0)
            {
                return Fail($"its source generators report errors: {Describe(generatorErrors)}");
            }

            compilation = (CSharpCompilation)generated;
            generatorNames = runResults.Where(x => x.GeneratedSources.Length > 0).Select(x => x.Generator.GetGeneratorType().FullName ?? x.Generator.GetGeneratorType().Name).Distinct(StringComparer.Ordinal).ToValueArray();
        }

        return new CompiledUnit(unit, compilation, null, generatorNames, referencePaths.ToValueArray(), siblings.ToValueArray()) { GeneratorUnits = generatorUnits.ToValueArray(), SkippedGenerators = skippedGenerators.ToValueArray() };
    }

    private GeneratorSet LoadGenerators(string path)
    {
        // A generator that cannot be loaded makes no sources, and the compiler only warns about it, such as one that was built for a newer compiler than the one of the process,
        // so a failure to load is what tells that the sources would not be the ones of a build.
        var failures = new List<string>();
        var reference = new AnalyzerFileReference(path, this.analyzerLoader);
        reference.AnalyzerLoadFailed += (_, failure) =>
        {
            if (failure.ErrorCode == AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers)
            {
                return;
            }

            var compiler = failure.ReferencedCompilerVersion is { } version ? $", it was built for the compiler {version} and the one of sva is {typeof(Compilation).Assembly.GetName().Version}" : string.Empty;
            failures.Add($"{failure.ErrorCode}{(failure.TypeName == null ? string.Empty : $" {failure.TypeName}")}: {failure.Message}{compiler}");
        };

        try
        {
            using var image = File.OpenRead(path);
            var compilerVersion = GetReferencedCompilerVersion(image);
            var generators = reference.GetGenerators(LanguageNames.CSharp);
            return failures.Count > 0
                ? new GeneratorSet([], $"the analyzer '{path}' could not be loaded: {string.Join("; ", failures)}") { CompilerVersion = compilerVersion }
                : new GeneratorSet(generators, null) { CompilerVersion = compilerVersion };
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return new GeneratorSet([], $"the analyzer '{path}' could not be loaded: {exception.Message}");
        }
    }

    private Task<GeneratorSet> GetProjectGeneratorsAsync(DesignTimeUnit generatorUnit)
    {
        return this.projectGenerators.GetOrAdd(generatorUnit, x => new Lazy<Task<GeneratorSet>>(() => this.LoadProjectGeneratorsAsync(x))).Value;
    }

    private async Task<GeneratorSet> LoadProjectGeneratorsAsync(DesignTimeUnit generatorUnit)
    {
        // A generator of a project of the repository is compiled in full and loaded from memory, with the projects it references.
        var compiled = await this.GetCompiledAsync(generatorUnit).ConfigureAwait(false);
        var image = await this.GetFullImageAsync(generatorUnit).ConfigureAwait(false);
        if (compiled.Failure != null || image == null)
        {
            return new GeneratorSet([], $"the source generator project {generatorUnit} could not be compiled: {compiled.Failure ?? "the compiler reports errors"}");
        }

        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<DesignTimeUnit>(compiled.Siblings);
        while (queue.TryDequeue(out var sibling))
        {
            if (images.ContainsKey(sibling.AssemblyName))
            {
                continue;
            }

            if (await this.GetFullImageAsync(sibling).ConfigureAwait(false) is not { } siblingImage)
            {
                return new GeneratorSet([], $"the project {sibling}, which the source generator project {generatorUnit} references, could not be compiled");
            }

            images[sibling.AssemblyName] = siblingImage;
            foreach (var next in (await this.GetCompiledAsync(sibling).ConfigureAwait(false)).Siblings)
            {
                queue.Enqueue(next);
            }
        }

        var paths = compiled.References.GroupBy(x => Path.GetFileNameWithoutExtension(x), StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var context = new InMemoryGeneratorLoadContext(generatorUnit.AssemblyName, images, paths);
        Assembly assembly;
        try
        {
            using var stream = new MemoryStream(image, false);
            assembly = context.LoadFromStream(stream);
        }
        catch (BadImageFormatException exception)
        {
            return new GeneratorSet([], $"the source generator project {generatorUnit} could not be loaded: {exception.Message}");
        }

        using var metadata = new MemoryStream(image, false);
        var compilerVersion = GetReferencedCompilerVersion(metadata);
        return CreateGenerators(assembly).TryGet(out var generators, out var error)
            ? new GeneratorSet(generators, null) { CompilerVersion = compilerVersion }
            : new GeneratorSet([], $"the source generator project {generatorUnit} could not be loaded: {error}") { CompilerVersion = compilerVersion };
    }

    private Task<byte[]?> GetFullImageAsync(DesignTimeUnit unit)
    {
        return this.fullImages.GetOrAdd(unit, x => new Lazy<Task<byte[]?>>(async () =>
        {
            var compiled = await this.GetCompiledAsync(x).ConfigureAwait(false);
            if (compiled.Compilation == null)
            {
                return null;
            }

            using var stream = new MemoryStream();
            return WithoutWarningsAsErrors(compiled.Compilation).Emit(stream, cancellationToken: this.cancellationToken).Success ? stream.ToArray() : null;
        })).Value;
    }

    /// <summary>
    /// A target framework of a project, compiled with its source generators.
    /// </summary>
    /// <param name="Unit">The target framework of the project.</param>
    /// <param name="Compilation">The compilation, or <c>null</c> when it failed.</param>
    /// <param name="Failure">Why it could not be compiled as a build would compile it, or <c>null</c>.</param>
    /// <param name="Generators">The names of the source generators that made sources.</param>
    /// <param name="References">The full paths of the assemblies on disk that it references.</param>
    /// <param name="Siblings">The target frameworks of the projects that it references.</param>
    private sealed record CompiledUnit(DesignTimeUnit Unit, CSharpCompilation? Compilation, string? Failure, ValueArray<string> Generators, ValueArray<string> References, ValueArray<DesignTimeUnit> Siblings)
    {
        /// <summary>
        /// Gets the target frameworks of the projects that it references as analyzers.
        /// </summary>
        public ValueArray<DesignTimeUnit> GeneratorUnits { get; init; } = ValueArray<DesignTimeUnit>.Empty;

        /// <summary>
        /// Gets what tells about the source generators that the compiler of the build does not run.
        /// </summary>
        public ValueArray<string> SkippedGenerators { get; init; } = ValueArray<string>.Empty;
    }

    /// <summary>
    /// The source generators of an analyzer, or why they could not be loaded.
    /// </summary>
    /// <param name="Generators">The generators.</param>
    /// <param name="Failure">Why they could not be loaded, or <c>null</c>.</param>
    private sealed record GeneratorSet(ImmutableArray<ISourceGenerator> Generators, string? Failure)
    {
        /// <summary>
        /// Gets the version of the compiler that they were built for, or <c>null</c> when it is not known.
        /// </summary>
        public Version? CompilerVersion { get; init; }
    }

    /// <summary>
    /// The metadata of the assembly of a target framework, or why it could not be emitted.
    /// </summary>
    /// <param name="Image">The metadata, or the default when it could not be emitted.</param>
    /// <param name="Errors">The errors, or <c>null</c>.</param>
    private sealed record MetadataImage(ImmutableArray<byte> Image, string? Errors);
}
