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
using System.Runtime.ExceptionServices;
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
        using var output = new MemoryStream();
        var result = await this.RunCoreAsync(input, (stream, token) => stream.CopyToAsync(output, token), cancellationToken, arguments).ConfigureAwait(false);
        return result.TryGet(out var commandResult, out var error) ? R.Success(commandResult with { Output = output.ToArray() }) : R.Error(error);
    }

    /// <summary>
    /// Runs git with the specified arguments and hands what it writes to a reader as it writes it, so that a large output, such as an archive, is not held in memory.
    /// </summary>
    /// <param name="readOutput">Reads the standard output of git, without disposing it: what it leaves unread is read to the end after it, so that git is not ended by a closed pipe.
    /// What it throws, other than a cancellation, is thrown again once git has ended, unless git failed, which is then what is returned: a reader fails as well when git stops writing in the middle.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The exit code and the error of git, without its output, or the reason git could not be run.</returns>
    public async Task<R<GitCommandResult, GitError>> StreamAsync(Func<Stream, CancellationToken, Task> readOutput, CancellationToken cancellationToken, params string[] arguments)
    {
        ExceptionDispatchInfo? readFailure = null;
        var result = await this.RunCoreAsync(
            null,
            async (stream, token) =>
            {
                try
                {
                    await readOutput(stream, token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // Git may still be writing, and waits for room in the pipe until the rest is read, after which its exit code tells whether it or the reader failed.
                    readFailure = ExceptionDispatchInfo.Capture(exception);
                }

                // A reader may stop before the end, such as a tar reader at the end of the archive, before the blocks that pad it.
                await stream.CopyToAsync(Stream.Null, token).ConfigureAwait(false);
            },
            cancellationToken,
            arguments).ConfigureAwait(false);
        if (readFailure != null && (!result.TryGet(out var commandResult, out _) || commandResult.ExitCode == 0))
        {
            readFailure.Throw();
        }

        return result;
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

    private static async Task ReadOutputAsync(Process process, Func<Stream, CancellationToken, Task> readOutput, CancellationToken cancellationToken)
    {
        try
        {
            await readOutput(process.StandardOutput.BaseStream, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Git is ended at once when its output is not read to the end, since it would wait for room in the pipe, and its error would never end, which is waited for as well.
            Kill(process);
            throw;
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

    private async Task<R<GitCommandResult, GitError>> RunCoreAsync(string? input, Func<Stream, CancellationToken, Task> readOutput, CancellationToken cancellationToken, string[] arguments)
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
            var inputTask = WriteInputAsync(process, input, cancellationToken);
            var outputTask = ReadOutputAsync(process, readOutput, cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(inputTask, outputTask, errorTask).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return R.Success(new GitCommandResult(string.Join(' ', arguments), process.ExitCode, [], await errorTask.ConfigureAwait(false)));
        }
        catch
        {
            // Git is not left running when its output is not read to the end, which would keep it waiting for room in the pipe.
            Kill(process);
            throw;
        }
    }
}
