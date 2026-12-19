// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PredictedApi.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.DesignTime;

using System;
using System.Collections.Generic;
using System.Linq;
using NuGet.Frameworks;
using Sundew.Base.Collections.Immutable;
using Sundew.ChangeAnalysis.Versioning.Packaging;

/// <summary>
/// Gives the packages that were made from their projects the assemblies that were compiled from them, so that their public API is compared.
/// </summary>
public static class PredictedApi
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Gives the packages the assemblies of their projects, one for each framework, in <c>lib/</c> as a build packs them.
    /// A package gets them for all of its frameworks or for none, since one without an assembly would compare as one whose assembly was removed: it then has the reason, see <see cref="PackageApi.NotPredicted"/>.
    /// </summary>
    /// <param name="packages">The packages, see <see cref="Projects.ProjectPackages"/>.</param>
    /// <param name="unitApis">The assemblies that were compiled, see <see cref="DesignTimeCompiler"/>.</param>
    /// <returns>The packages, those with frameworks and without assemblies with the assemblies of their projects.</returns>
    public static ValueArray<Package> Attach(IReadOnlyList<Package> packages, IReadOnlyList<UnitApi> unitApis)
    {
        return packages.Select(package => Attach(package, unitApis)).ToValueArray();
    }

    private static Package Attach(Package package, IReadOnlyList<UnitApi> unitApis)
    {
        if (package.Api is not PackageApi.NotCompiled || package.Frameworks.Count == 0)
        {
            return package;
        }

        // A package whose project was not compiled, such as one that is not compared, is left as it is.
        var units = unitApis.Where(x => PathComparer.Equals(x.Unit.ProjectFilePath, package.Source)).ToList();
        if (units.Count == 0)
        {
            return package;
        }

        var reasons = new List<string>();
        var frameworks = new List<PackageFramework>();
        foreach (var framework in package.Frameworks)
        {
            switch (units.FirstOrDefault(x => NuGetFramework.Parse(x.Unit.TargetFramework) == framework.Framework))
            {
                case null:
                    reasons.Add($"{framework.Name} was not compiled");
                    break;
                case UnitApi.NotPredicted notPredicted:
                    reasons.Add($"{framework.Name}: {notPredicted.Reason}");
                    break;
                case UnitApi.Predicted predicted:
                    frameworks.Add(framework with { Assemblies = new[] { new PackageAssembly($"lib/{framework.Name}/{predicted.Unit.AssemblyName}.dll", predicted.Image) }.ToValueArray(), ReferencedAssemblies = predicted.References });
                    break;
            }
        }

        return reasons.Count > 0
            ? package with { Api = new PackageApi.NotPredicted($"the assemblies of {package.Id} could not be compiled from its project: {string.Join("; ", reasons)}") }
            : package with { Frameworks = frameworks.ToValueArray(), Api = new PackageApi.Predicted() };
    }
}
