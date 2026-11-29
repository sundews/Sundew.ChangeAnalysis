// --------------------------------------------------------------------------------------------------------------------
// <copyright file="IndexedProjectSource.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;
using Sundew.ChangeAnalysis.Impact.Indexing;

/// <summary>
/// A project whose index exists already, because it was read from the assembly that the project was compiled to.
/// </summary>
internal sealed class IndexedProjectSource : ProjectSource
{
    private readonly ProjectIndex index;

    public IndexedProjectSource(ProjectIndex index)
        : base(index.AssemblyName, index.ProjectFilePath, index.ReferencedAssemblies, GetParseOptions(index))
    {
        this.index = index;
    }

    public override IEnumerable<string> FilePaths => this.index.Files.Select(x => x.Path);

    public override bool HasFileDeclarations => this.index.Files.All(x => !x.Declarations.IsDefault);

    public override ProjectIndex GetIndex(CancellationToken cancellationToken)
    {
        return this.index;
    }

    public override ImmutableArray<IndexedEntryPoint> GetEntryPoints(CancellationToken cancellationToken)
    {
        return this.index.EntryPoints;
    }

    private static CSharpParseOptions GetParseOptions(ProjectIndex index)
    {
        // A language version that is newer than this compiler knows is one whose syntax it can only try to parse as its own newest.
        var languageVersion = LanguageVersionFacts.TryParse(index.LanguageVersion, out var parsedLanguageVersion) ? parsedLanguageVersion : LanguageVersion.Preview;
        return CSharpParseOptions.Default.WithLanguageVersion(languageVersion).WithPreprocessorSymbols(index.PreprocessorSymbols);
    }
}
