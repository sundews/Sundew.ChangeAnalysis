// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ApiCompatFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Development.IntegrationTests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using AwesomeAssertions;

/// <summary>
/// Compares the findings for the cases of the fixtures to what the tool of the .NET SDK for comparing assemblies says about the same cases.
/// The tool reports what breaks the consumers of an assembly, without a level, so each case that it reports a break for has to have a major finding.
/// The reverse does not hold: the tool leaves out most of what only breaks consumers when they are compiled again.
/// </summary>
public class ApiCompatFixture
{
    private const string ToolPathKey = "ApiCompatToolPath";
    private const string AssemblyNamePrefix = "Case";
    private const string MajorPrefix = "MA";

    // The breaks that the tool reports and that the comparison gives a lower level, with the reason.
    private static readonly string[] BreaksThatAreNotMajor =
    [
        // The tool matches a generic type or method by its name together with the names of its type parameters, so one whose type parameter
        // was renamed looks like one that was removed. No code that uses a type or method names its type parameters.
        "TypeParameterIsRenamed: CP0001 T:Box`1",
        "TypeParameterOfMethodIsRenamed: CP0002 M:Box.Get``1(``0)",

        // A method that became an extension method looks like another method to the tool as well. Code that calls it as a static method goes on to do so.
        "ThisIsAdded: CP0002 M:Numbers.Twice(System.Int32)",

        // No C# code names the parameters of an operator.
        "ParameterOfOperatorIsRenamed: CP0017 M:Money.op_Addition(Money,Money)$0",
        "ParameterOfOperatorIsRenamed: CP0017 M:Money.op_Addition(Money,Money)$1",

        // A static member that is not abstract is nothing that a type that implements the interface has to implement.
        "InterfaceGainsStaticMember: CP0006 P:IStore.Count",

        // A type that derives from a generic type says the constraints of its own type parameters, which stay valid when the base asks for less.
        // That is not so for a method that overrides a generic method, which is a major change here as well.
        "ConstraintIsRemoved: CP0021 T:Box`1``0:class",
        "NotNullConstraintIsRemoved: CP0021 T:Box`1``0:notnull",

        // The consumers of experimental API have accepted that it breaks, which is a rule of its own here.
        "ExperimentalTypeIsRemoved: CP0001 T:Order",
        "MemberOfExperimentalTypeIsRemoved: CP0002 M:Order.Cancel",
        "ParameterOfExperimentalMemberChanges: CP0002 M:Order.Send(System.Int32)",
    ];

    [Test]
    public async Task Compare_When_ApiCompatReportsABreakForACase_Then_CaseShouldHaveAMajorFindingUnlessItIsKnownWhyNot()
    {
        var cases = ApiCases.All;
        var directory = Path.Combine(Path.GetTempPath(), "Sundew.ChangeAnalysis.Versioning", Guid.NewGuid().ToString("N"));
        try
        {
            // The tool matches the assemblies of the two directories by their names, so each case gets a name of its own.
            var leftDirectory = Directory.CreateDirectory(Path.Combine(directory, "left")).FullName;
            var rightDirectory = Directory.CreateDirectory(Path.Combine(directory, "right")).FullName;
            for (var index = 0; index < cases.Count; index++)
            {
                var assemblyName = AssemblyNamePrefix + index;
                await File.WriteAllBytesAsync(Path.Combine(leftDirectory, assemblyName + ".dll"), TestApi.Emit(TestApi.Compile(cases[index].Before, assemblyName)));
                await File.WriteAllBytesAsync(Path.Combine(rightDirectory, assemblyName + ".dll"), TestApi.Emit(TestApi.Compile(cases[index].After, assemblyName)));
            }

            var breaksPath = Path.Combine(directory, "breaks.xml");
            var frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
            var output = await RunToolAsync(
                "--left",
                leftDirectory,
                "--right",
                rightDirectory,
                "--left-assembly-references",
                frameworkDirectory,
                "--right-assembly-references",
                frameworkDirectory,
                "--enable-rule-cannot-change-parameter-name",
                "--generate-suppression-file",
                "--suppression-output-file",
                breaksPath);

            // The file lists each break with the id of its rule, the symbol it is about and the assemblies it was found in.
            File.Exists(breaksPath).Should().BeTrue(output);
            var breaks = XDocument.Load(breaksPath).Root!.Elements("Suppression")
                .Select(x => (Rule: x.Element("DiagnosticId")!.Value, Target: x.Element("Target")?.Value, Case: cases[int.Parse(Path.GetFileNameWithoutExtension(x.Element("Left")!.Value)[AssemblyNamePrefix.Length..])]))
                .ToList();
            var breaksWithoutMajorFinding = breaks
                .Where(x => !TestApi.Compare(x.Case).FromSources.Any(finding => finding.StartsWith(MajorPrefix, StringComparison.Ordinal)))
                .Select(x => $"{x.Case.Name}: {x.Rule} {x.Target}")
                .ToList();

            breaks.Select(x => x.Case).Distinct().Should().HaveCountGreaterThan(50, "the tool should report a break for many of the cases");
            breaksWithoutMajorFinding.Should().BeEquivalentTo(BreaksThatAreNotMajor);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static async Task<string> RunToolAsync(params string[] arguments)
    {
        var toolPath = Path.GetFullPath(typeof(ApiCompatFixture).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == ToolPathKey).Value!);
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        foreach (var argument in new List<string> { "exec", toolPath }.Concat(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return $"The tool exited with {process.ExitCode}:{Environment.NewLine}{output}{Environment.NewLine}{await error}";
    }
}
