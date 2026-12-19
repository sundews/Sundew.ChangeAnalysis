// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TemporaryRepository.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Git.Development.IntegrationTests;

using System;
using System.Diagnostics;
using System.IO;
using System.Text;

/// <summary>
/// A git repository in a temporary directory, which is deleted when the repository is disposed.
/// </summary>
internal sealed class TemporaryRepository : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly string directory;
    private readonly string repositoryDirectory;

    /// <summary>
    /// Initializes a new instance of the <see cref="TemporaryRepository"/> class.
    /// </summary>
    /// <param name="isRepository">A value indicating whether the directory is made a git repository.</param>
    /// <param name="folder">The folder of the repository in the temporary directory, so that files can be written above the repository, or <c>null</c> for the temporary directory itself.</param>
    public TemporaryRepository(bool isRepository = true, string? folder = null)
    {
        this.directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Sundew.ChangeAnalysis.Git", Guid.NewGuid().ToString("N"));
        this.repositoryDirectory = folder == null ? this.directory : System.IO.Path.Combine(this.directory, folder);
        Directory.CreateDirectory(this.repositoryDirectory);
        this.Path = this.repositoryDirectory;
        if (isRepository)
        {
            this.Git("init", "--initial-branch=main");
            this.Configure();

            // Git tells the path of the repository the way the file system does, which may differ from the path of the temporary directory.
            this.Path = System.IO.Path.GetFullPath(this.Git("rev-parse", "--show-toplevel").Trim());
        }
    }

    private TemporaryRepository(string directory)
    {
        this.directory = directory;
        this.repositoryDirectory = directory;
        this.Path = directory;
        this.Configure();
        this.Path = System.IO.Path.GetFullPath(this.Git("rev-parse", "--show-toplevel").Trim());
    }

    public string Path { get; }

    public string GetPath(string relativePath)
    {
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(this.Path, relativePath));
    }

    public string Write(string relativePath, string text, bool hasByteOrderMark = false)
    {
        var path = this.GetPath(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, hasByteOrderMark ? Encoding.UTF8 : Utf8);
        return path;
    }

    public void Delete(string relativePath)
    {
        File.Delete(this.GetPath(relativePath));
    }

    public void Move(string relativePath, string newRelativePath)
    {
        var newPath = this.GetPath(newRelativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(newPath)!);
        File.Move(this.GetPath(relativePath), newPath);
    }

    /// <summary>
    /// Commits everything that has changed in the working tree.
    /// </summary>
    /// <param name="message">The commit message.</param>
    /// <returns>The id of the commit.</returns>
    public string Commit(string message)
    {
        this.Git("add", "--all");
        this.Git("commit", "--message", message);
        return this.Git("rev-parse", "HEAD").Trim();
    }

    /// <summary>
    /// Clones the repository with only its latest commit.
    /// </summary>
    /// <returns>The clone.</returns>
    public TemporaryRepository CloneShallow()
    {
        var cloneDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Sundew.ChangeAnalysis.Git", Guid.NewGuid().ToString("N"));
        this.Git("clone", "--depth", "1", new Uri(this.Path).AbsoluteUri, cloneDirectory);
        return new TemporaryRepository(cloneDirectory);
    }

    public string Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = this.repositoryDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed with exit code {process.ExitCode}: {error.Result}");
        }

        return output;
    }

    public void Dispose()
    {
        if (!Directory.Exists(this.directory))
        {
            return;
        }

        // Git makes the files of its objects read-only, which keeps them from being deleted on Windows.
        foreach (var file in Directory.EnumerateFiles(this.directory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.directory, true);
    }

    private void Configure()
    {
        // The tests must not depend on how git is configured for the user who runs them.
        this.Git("config", "user.name", "Sundew");
        this.Git("config", "user.email", "sundew@example.com");
        this.Git("config", "commit.gpgsign", "false");
        this.Git("config", "core.autocrlf", "false");
    }
}
