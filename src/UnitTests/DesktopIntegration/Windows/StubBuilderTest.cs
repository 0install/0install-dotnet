// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Runtime.Versioning;
using System.Security.Cryptography;
using NanoByte.Common.Native;
using ZeroInstall.Store.Icons;

namespace ZeroInstall.DesktopIntegration.Windows;

/// <summary>
/// Contains test methods for <see cref="StubBuilder"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public class StubBuilderTest : TestWithRedirect
{
    private readonly StubBuilder _stubBuilder = new(Mock.Of<IIconStore>());

    public StubBuilderTest()
    {
        Assert.SkipUnless(WindowsUtils.IsWindows, "StubBuilder is only used on Windows");
    }

    [Fact]
    public void TestGetRunCommandLineCli()
    {
        var target = new FeedTarget(FeedTest.Test1Uri, FeedTest.CreateTestFeed());
        target.Feed.EntryPoints[0].NeedsTerminal = true;

        var commandLine = _stubBuilder.GetRunCommandLine(target, command: null, machineWide: false);

        commandLine.Should().HaveCount(1);
        using var stream = File.OpenRead(commandLine[0]);
        SHA1.Create().ComputeHash(stream)
             // Ensure deterministic generation
            .Should().Equal(0x7F, 0x01, 0x54, 0x4E, 0x53, 0xAF, 0xAA, 0x4B, 0x36, 0x55, 0x1F, 0x9C, 0x54, 0xA6, 0x49, 0x5B, 0x18, 0xD4, 0x60, 0x22);
    }

    [Fact]
    public void TestGetRunCommandLineGui()
    {
        var target = new FeedTarget(FeedTest.Test1Uri, FeedTest.CreateTestFeed());

        var commandLine = _stubBuilder.GetRunCommandLine(target, command: null, machineWide: false);

        commandLine.Should().HaveCount(1);
        using var stream = File.OpenRead(commandLine[0]);
        SHA1.Create().ComputeHash(stream)
             // Ensure deterministic generation
            .Should().Equal(0x39, 0x41, 0xCD, 0x75, 0xE2, 0x09, 0x41, 0xE3, 0xB6, 0x03, 0x86, 0x65, 0xCE, 0x4F, 0x56, 0x9E, 0x39, 0xAD, 0xB9, 0x94);
    }

    [Theory, MemberData(nameof(LauncherTestUtils.TrickyArguments), MemberType = typeof(LauncherTestUtils))]
    public void StubPassesArguments(string[] args)
    {
        using var tempDir = new TemporaryDirectory("0install-test-stub");
        string echoPath = Path.Combine(tempDir, "echo.exe"), stubPath = Path.Combine(tempDir, "stub.exe");
        LauncherTestUtils.CompileEcho(echoPath);
        LauncherTestUtils.Compile(StubBuilder.GetCode(exe: echoPath, arguments: ["run"], title: "Test"), stubPath); // Absolute path prevents launching a real 0install instance

        LauncherTestUtils.Run(stubPath, args)
                         .Should().Be(string.Concat(args.Prepend("run").Select(x => $"[{x}]")));
    }
}
