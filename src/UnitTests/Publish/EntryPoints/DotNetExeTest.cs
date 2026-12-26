// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;

namespace ZeroInstall.Publish.EntryPoints;

/// <summary>
/// Contains test methods for <see cref="DotNetExe"/>.
/// </summary>
public class DotNetExeTest : CandidateTest
{
    public static readonly DotNetExe Reference = new()
    {
        RelativePath = "dotnet.exe",
        Name = "dotnet",
        Summary = "a Hello World application",
        Version = new("1.2.3.0"),
        RuntimeVersion = new("6.0.0"),
        NeedsTerminal = true
    };

    public static readonly DotNetExe ReferenceAspNetCore = new()
    {
        RelativePath = "dotnet-aspnetcore.exe",
        Name = "dotnet-aspnetcore",
        Summary = "a Hello World application",
        Version = new("1.2.3.0"),
        RuntimeVersion = new("6.0.0"),
        NeedsTerminal = true,
        NeedsAspNetCore = true
    };

    public static readonly DotNetExe ReferenceWindowsDesktop = new()
    {
        RelativePath = "dotnet-windowsdesktop.exe",
        Architecture = new(OS.Windows, Cpu.X64),
        Name = "dotnet-windowsdesktop",
        Summary = "a Hello World application",
        Version = new("1.2.3.0"),
        RuntimeVersion = new("6.0.0")
    };

    public DotNetExeTest()
    {
        Assert.SkipUnless(WindowsUtils.IsWindows, reason: "Non-Windows systems cannot parse PE headers.");
    }

    [Fact]
    public void CommandLine()
    {
        Deploy($"{Reference.RelativePath![..^4]}.runtimeconfig.json");
        Deploy(DotNetDllTest.Reference);
        TestAnalyze(Reference);
    }

    [Fact]
    public void AspNetCore()
    {
        Deploy($"{ReferenceAspNetCore.RelativePath![..^4]}.runtimeconfig.json");
        Deploy(DotNetDllTest.ReferenceAspNetCore);
        TestAnalyze(ReferenceAspNetCore);
    }

    [Fact]
    public void WindowsDesktop()
    {
        Deploy($"{ReferenceWindowsDesktop.RelativePath![..^4]}.runtimeconfig.json");
        Deploy(ReferenceWindowsDesktop.RelativePath.Replace(".exe", ".dll"));
        Deploy(ReferenceWindowsDesktop);
        TestAnalyze(ReferenceWindowsDesktop);
    }

    [Theory]
    [InlineData("dotnet", true)]
    [InlineData("dotnet-windowsdesktop", false)]
    public void SelfContained(string name, bool needsTerminal)
    {
        Deploy($"{name}.exe");
        Deploy($"{name}.dll");
        File.WriteAllText(Path.Combine(Directory.FullName, $"{name}.runtimeconfig.json"), DotNetDllTest.SelfContainedRuntimeConfig);

        var detect = new DetectCandidates(Directory.FullName);
        detect.Run(TestContext.Current.CancellationToken);

        var candidate = detect.Candidates.Should().ContainSingle().Which;
        candidate.Should().Be(new WindowsExe
        {
            RelativePath = $"{name}.exe",
            Name = name,
            Summary = "a Hello World application",
            Version = new("1.2.3.0"),
            Architecture = new(OS.Windows, Cpu.X64),
            NeedsTerminal = needsTerminal
        });
        candidate.CreateCommand().Should().Be(new Command {Name = name, Path = $"{name}.exe"});
    }
}
