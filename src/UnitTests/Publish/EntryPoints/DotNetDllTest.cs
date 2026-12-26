// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Publish.EntryPoints;

/// <summary>
/// Contains test methods for <see cref="DotNetDll"/>.
/// </summary>
public class DotNetDllTest : CandidateTest
{
    public static readonly DotNetDll Reference = new()
    {
        RelativePath = "dotnet.dll",
        Name = "dotnet",
        Summary = "a Hello World application",
        Version = new("1.2.3.0"),
        RuntimeVersion = new("6.0.0"),
        NeedsTerminal = true
    };

    public static readonly DotNetDll ReferenceAspNetCore = new()
    {
        RelativePath = "dotnet-aspnetcore.dll",
        Name = "dotnet-aspnetcore",
        Summary = "a Hello World application",
        Version = new("1.2.3.0"),
        RuntimeVersion = new("6.0.0"),
        NeedsTerminal = true,
        NeedsAspNetCore = true
    };

    [Fact]
    public void CommandLine()
    {
        Deploy(Reference.RelativePath!.Replace(".dll", ".runtimeconfig.json"));
        TestAnalyze(Reference);
    }

    [Fact]
    public void AspNetCore()
    {
        Deploy(ReferenceAspNetCore.RelativePath!.Replace(".dll", ".runtimeconfig.json"));
        TestAnalyze(ReferenceAspNetCore);
    }

    [Fact]
    public void WindowsDesktopWithoutExe()
    {
        Deploy("dotnet-windowsdesktop.runtimeconfig.json");

        var candidate = new DotNetDll();
        candidate.Analyze(baseDirectory: Directory, file: Deploy("dotnet-windowsdesktop.dll")).Should().BeTrue();
        candidate.NeedsTerminal.Should().BeTrue();
        candidate.Architecture.Should().Be(new Architecture());
    }

    [Theory]
    [InlineData("8", "8..!8.1")]
    [InlineData("8.0", "8.0..!8.1")]
    [InlineData("8.1.2", "8.1.2..!8.2")]
    public void RuntimeVersionRange(string runtimeVersion, string expectedRange)
        => new DotNetDll {RelativePath = "app.dll", NeedsTerminal = true, RuntimeVersion = new(runtimeVersion)}
          .CreateCommand().Runner!.Versions.Should().Be(new VersionRange(expectedRange));

    /// <summary>The configuration of an app that bundles the .NET Runtime.</summary>
    internal const string SelfContainedRuntimeConfig = """
        {
          "runtimeOptions": {
            "tfm": "net6.0",
            "includedFrameworks": [
              {
                "name": "Microsoft.NETCore.App",
                "version": "6.0.0"
              }
            ]
          }
        }
        """;

    [Fact]
    public void SelfContained()
    {
        File.WriteAllText(Path.Combine(Directory.FullName, "dotnet.runtimeconfig.json"), SelfContainedRuntimeConfig);
        new DotNetDll().Analyze(baseDirectory: Directory, file: Deploy(Reference)).Should().BeFalse();
    }
}
