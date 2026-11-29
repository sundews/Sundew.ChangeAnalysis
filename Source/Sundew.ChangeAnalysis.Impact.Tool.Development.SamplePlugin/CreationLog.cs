// --------------------------------------------------------------------------------------------------------------------
// <copyright file="CreationLog.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Tool.Development.SamplePlugin;

using System;
using System.IO;

/// <summary>
/// Writes which plugins were created to the file that the environment names, so that the tests can tell which plugin code ran.
/// </summary>
public static class CreationLog
{
    public const string VariableName = "SUNDEW_CHANGEANALYSIS_SAMPLEPLUGIN_LOG";

    public static void Write(string pluginName)
    {
        var path = Environment.GetEnvironmentVariable(VariableName);
        if (!string.IsNullOrEmpty(path))
        {
            File.AppendAllText(path, pluginName + Environment.NewLine);
        }
    }
}
