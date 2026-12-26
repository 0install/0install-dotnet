// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.DesktopIntegration.Unix;

/// <summary>
/// Contains test methods for <see cref="SyncIntegrationManager"/> that modify the filesystem.
/// </summary>
public class SyncIntegrationManagerFileTest() : TestWithHome(macOS: false)
{
    private const string CryptoKey = "abc123";

    private readonly Feed _feed = new() {Name = "Test"};

    /// <summary>
    /// Performs a sync with an <see cref="AppList"/> stored in a local directory instead of on a server.
    /// </summary>
    private void Sync(AppList appListServer)
    {
        string serverDir = Directory.CreateDirectory(HomeFile("server")).FullName;
        using (var stream = File.Create(Path.Combine(serverDir, "app-list")))
            appListServer.SaveXmlZip(stream, CryptoKey);

        var config = new Config
        {
            SyncServer = new(new Uri(serverDir + "/").AbsoluteUri),
            SyncServerUsername = "dummy",
            SyncServerPassword = "dummy",
            SyncCryptoKey = CryptoKey
        };
        using var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, SyncIntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(config, _ => _feed, new SilentTaskHandler()));
        integrationManager.Sync();
    }

    [Fact]
    public void NotifiesDesktopEnvironmentAboutAddedApp()
    {
        // Replace tool for updating databases with a mock
        string toolDir = Directory.CreateDirectory(HomeFile("tools")).FullName, toolPath = Path.Combine(toolDir, "update-desktop-database");
        File.WriteAllText(toolPath, $"#!/bin/sh\necho \"$@\" >> {HomeFile("updated").EscapeArgumentPosix()}\n");
        FileUtils.SetExecutable(toolPath, true);
        Environment.SetEnvironmentVariable("PATH", $"{toolDir}:{OriginalPath}");

        string applicationsDir = Directory.CreateDirectory(HomeFile(".local/share/applications")).FullName;

        Sync(new() {Entries = {new() {InterfaceUri = FeedTest.Test1Uri, Name = "Test", AccessPoints = new() {Entries = {new MockAccessPoint()}}}}});

        File.Exists(HomeFile("updated")).Should().BeTrue(because: "Desktop environment should be told about newly applied access points");
        File.ReadAllLines(HomeFile("updated")).Should().Equal(applicationsDir);
    }
}
