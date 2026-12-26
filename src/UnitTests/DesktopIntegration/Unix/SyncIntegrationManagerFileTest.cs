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

    [Fact]
    public void ConflictKeepsAliasOfExistingApp()
    {
        using (var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new SilentTaskHandler())))
        {
            var appEntry = integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, _feed));
            integrationManager.AddAccessPoints(appEntry, _feed, [new AccessPoints.AppAlias {Name = "my-alias"}]);
        }
        string aliasPath = HomeFile(".local/bin/my-alias"), alias = File.ReadAllText(aliasPath);

        Assert.Throws<ConflictException>(() => Sync(new()
        {
            Entries = {new() {InterfaceUri = FeedTest.Test2Uri, Name = "Test", AccessPoints = new() {Entries = {new AccessPoints.AppAlias {Name = "my-alias"}}}}}
        }));

        File.Exists(aliasPath).Should().BeTrue(because: "Alias belongs to app that was already there before the sync");
        File.ReadAllText(aliasPath).Should().Be(alias);
        XmlStorage.LoadXml<AppList>(AppList.GetDefaultPath()).Entries.Select(x => x.InterfaceUri).Should().Equal(FeedTest.Test1Uri);
    }
}
