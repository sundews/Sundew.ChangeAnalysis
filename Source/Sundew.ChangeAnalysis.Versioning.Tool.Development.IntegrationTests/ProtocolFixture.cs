// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ProtocolFixture.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Versioning.Tool.Development.IntegrationTests;

using System.Collections.Generic;
using System.Text.Json;
using AwesomeAssertions;
using Sundew.ChangeAnalysis.BuildHost;

/// <summary>
/// Tests the messages between the tool and its build host, one JSON object on each line.
/// </summary>
public class ProtocolFixture
{
    [Test]
    public void Serialize_When_ARequestIsWritten_Then_ItShouldBeOneLineThatReadsBackTheSame()
    {
        var request = new Protocol.HostRequest(3, Protocol.DesignTimeBuild, new Protocol.DesignTimeBuildRequest("C:/Shop/Shop.csproj", new Dictionary<string, string> { ["Configuration"] = "Release" }));

        var line = JsonSerializer.Serialize(request, Protocol.Context.Default.HostRequest);
        var read = JsonSerializer.Deserialize(line, Protocol.Context.Default.HostRequest)!;

        line.Should().NotContain("\n").And.Contain("\"designTimeBuild\":{\"projectFilePath\"");
        read.Id.Should().Be(3);
        read.Kind.Should().Be(Protocol.DesignTimeBuild);
        read.DesignTimeBuild!.GlobalProperties.Should().Equal(request.DesignTimeBuild!.GlobalProperties);
    }

    [Test]
    public void Serialize_When_AResponseHasNoError_Then_TheErrorShouldBeLeftOut()
    {
        var framework = new Protocol.DesignTimeTargetResult("net10.0", true, [], "C:/Shop", "Shop", "C:/Shop/bin/Shop.dll", null, ["/target:library", "Order.cs"], [], new Dictionary<string, string> { ["Newtonsoft.Json"] = "13.0.3" }, ["View.xaml(1,2): MC1000: Unknown build error"], "5.12.0.0");
        var response = new Protocol.HostResponse(3, null, new Protocol.DesignTimeBuildResponse("C:/Shop/obj/project.assets.json", true, [framework], [], "C#"));

        var line = JsonSerializer.Serialize(response, Protocol.Context.Default.HostResponse);
        var read = JsonSerializer.Deserialize(line, Protocol.Context.Default.HostResponse)!;

        line.Should().NotContain("\"error\"").And.NotContain("\"targetRefPath\"");
        read.DesignTimeBuild!.Frameworks[0].CscCommandLineArgs.Should().Equal("/target:library", "Order.cs");
        read.DesignTimeBuild.Frameworks[0].PackageReferences.Should().ContainKey("Newtonsoft.Json");
        read.DesignTimeBuild.Frameworks[0].MarkupErrors.Should().Equal("View.xaml(1,2): MC1000: Unknown build error");
        read.DesignTimeBuild.Frameworks[0].CompilerVersion.Should().Be("5.12.0.0");
        read.DesignTimeBuild.Language.Should().Be("C#");
    }
}
