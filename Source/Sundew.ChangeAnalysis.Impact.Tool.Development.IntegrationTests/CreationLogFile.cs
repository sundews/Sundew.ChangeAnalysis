// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CreationLogFile.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// The file that the sample plugin writes the plugins it creates to, so that a test can tell which plugin code ran in the tool.
/// </summary>
public sealed class CreationLogFile
{
    // The name of the variable that the sample plugin reads. The plugin is not referenced by the tests, so the name is repeated here.
    private const string VariableName = "SUNDEW_CHANGEANALYSIS_SAMPLEPLUGIN_LOG";

    private readonly string path = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Impact.Tool", Guid.NewGuid().ToString("N") + ".log");

    /// <summary>
    /// Gets the environment that makes the plugin write to the file.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Environment => new Dictionary<string, string?> { [VariableName] = this.path };

    /// <summary>
    /// Reads the names of the plugins that were created.
    /// </summary>
    /// <returns>The names, in the order the plugins were created.</returns>
    public string[] Read()
    {
        return File.Exists(this.path) ? File.ReadAllLines(this.path) : [];
    }

    public void Delete()
    {
        File.Delete(this.path);
    }
}
