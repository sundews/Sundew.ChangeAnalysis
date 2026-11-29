// --------------------------------------------------------------------------------------------------------------------
// <copyright file="PhysicalPathFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Development.IntegrationTests;

using System;
using System.IO;
using AwesomeAssertions;

/// <summary>
/// Tests giving paths without the links in their directories.
/// </summary>
public class PhysicalPathFixture
{
    [Test]
    public void GetFile_When_ADirectoryOfThePathIsALink_Then_PathShouldBeInTheDirectoryItLinksTo()
    {
        // The directory for temporary files can itself be behind a link, as /var/folders is on macOS.
        var root = Path.Combine(PhysicalPath.ResolveDirectory(Path.GetTempPath()), "PhysicalPathFixture-" + Guid.NewGuid().ToString("N"));
        var target = Directory.CreateDirectory(Path.Combine(root, "target", "Shop")).Parent!.FullName;
        var link = Path.Combine(root, "link");
        try
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"A symbolic link cannot be created: {exception.Message}");
            }

            var physicalPath = new PhysicalPath();

            physicalPath.GetFile(Path.Combine(link, "Shop", "Order.cs")).Should().Be(Path.Combine(target, "Shop", "Order.cs"));
            physicalPath.GetDirectory(link + Path.DirectorySeparatorChar).Should().Be(target);
            PhysicalPath.ResolveDirectory(Path.Combine(link, "Missing", "Deeper")).Should().Be(Path.Combine(target, "Missing", "Deeper"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void GetFile_When_NoDirectoryOfThePathIsALink_Then_PathShouldBeItsFullPath()
    {
        var path = Path.Combine(PhysicalPath.ResolveDirectory(Path.GetTempPath()), "PhysicalPathFixture-" + Guid.NewGuid().ToString("N"), "Shop", "Order.cs");

        new PhysicalPath().GetFile(path).Should().Be(Path.GetFullPath(path));
    }
}
