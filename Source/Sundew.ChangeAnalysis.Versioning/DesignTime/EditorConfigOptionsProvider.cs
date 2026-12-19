// --------------------------------------------------------------------------------------------------------------------
// <copyright file="EditorConfigOptionsProvider.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

/// <summary>
/// The options that the analyzer config files of the compiler arguments give the source generators, such as the build properties that a project makes visible to them, as the compiler gives them.
/// Roslyn's own provider is internal.
/// </summary>
internal sealed class EditorConfigOptionsProvider : AnalyzerConfigOptionsProvider
{
    private readonly AnalyzerConfigSet configSet;
    private readonly ConcurrentDictionary<string, AnalyzerConfigOptions> optionsByPath = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="EditorConfigOptionsProvider"/> class.
    /// </summary>
    /// <param name="configSet">The analyzer config files.</param>
    public EditorConfigOptionsProvider(AnalyzerConfigSet configSet)
    {
        this.configSet = configSet;
        this.GlobalOptions = new DictionaryOptions(configSet.GlobalConfigOptions.AnalyzerOptions);
    }

    /// <inheritdoc/>
    public override AnalyzerConfigOptions GlobalOptions { get; }

    /// <inheritdoc/>
    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
    {
        return this.GetOptions(tree.FilePath);
    }

    /// <inheritdoc/>
    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
    {
        return this.GetOptions(textFile.Path);
    }

    private AnalyzerConfigOptions GetOptions(string path)
    {
        // As the compiler gives them: the options of the file, and the global options for the keys that the file does not set.
        return this.optionsByPath.GetOrAdd(path, x =>
        {
            var options = this.configSet.GlobalConfigOptions.AnalyzerOptions.ToBuilder();
            foreach (var (key, value) in this.configSet.GetOptionsForSourcePath(x).AnalyzerOptions)
            {
                options[key] = value;
            }

            return new DictionaryOptions(options.ToImmutable());
        });
    }

    private sealed class DictionaryOptions(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override IEnumerable<string> Keys => values.Keys;

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            return values.TryGetValue(key, out value);
        }
    }
}
