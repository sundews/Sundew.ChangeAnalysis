// --------------------------------------------------------------------------------------------------------------------
// <copyright file="GitCommandLine.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sundew.Base;

/// <summary>
/// Runs git commands in a directory.
/// </summary>
internal sealed class GitCommandLine
{
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly string executable;
    private readonly string workingDirectory;

    public GitCommandLine(string executable, string workingDirectory)
    {
        this.executable = executable;
        this.workingDirectory = workingDirectory;
    }

    /// <summary>
    /// Runs git with the specified arguments.
    /// </summary>
    /// <param name="input">The text that git reads from its standard input, if any.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>What git wrote and its exit code, or the reason git could not be run. A command that fails is not an error here, because for some commands the exit code is the answer.</returns>
    public async Task<R<GitCommandResult, GitError>> RunAsync(string? input, CancellationToken cancellationToken, params string[] arguments)
    {
        if (!Directory.Exists(this.workingDirectory))
        {
            return R.Error(GitError._NotARepository(this.workingDirectory));
        }

        var startInfo = new ProcessStartInfo(this.executable)
        {
            WorkingDirectory = this.workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // Git must neither wait for input nor take locks that get in the way of the git commands of others.
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return R.Error(GitError._GitNotFound(this.executable));
        }

        try
        {
            // The streams are read while the input is written, so that neither side waits for the other to make room in a pipe.
            using var output = new MemoryStream();
            var inputTask = WriteInputAsync(process, input, cancellationToken);
            var outputTask = process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(inputTask, outputTask, errorTask).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return R.Success(new GitCommandResult(string.Join(' ', arguments), process.ExitCode, output.ToArray(), await errorTask.ConfigureAwait(false)));
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw;
        }
    }

    /// <summary>
    /// Runs git with the specified arguments and gets what it wrote as text.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The text git wrote, or the reason the command failed.</returns>
    public async Task<R<string, GitError>> GetTextAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await this.RunAsync(null, cancellationToken, arguments).ConfigureAwait(false);
        if (!result.TryGet(out var commandResult, out var error))
        {
            return R.Error(error);
        }

        if (commandResult.ExitCode != 0)
        {
            return R.Error(commandResult.ToError());
        }

        return R.Success(commandResult.GetText());
    }

    private static async Task WriteInputAsync(Process process, string? input, CancellationToken cancellationToken)
    {
        try
        {
            if (!string.IsNullOrEmpty(input))
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Git has ended without reading all of its input, which its exit code and error tell more about.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(true);
        }
        catch (InvalidOperationException)
        {
            // The process has ended in the meantime.
        }
    }
}
