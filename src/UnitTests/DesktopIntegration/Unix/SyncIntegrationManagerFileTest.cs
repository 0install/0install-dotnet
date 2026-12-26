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

    /// <summary>
    /// Adds an app with an alias.
    /// </summary>
    /// <returns>The path of the alias.</returns>
    private string AddAlias(string aliasName)
    {
        using var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new SilentTaskHandler()));
        var appEntry = integrationManager.AppList.GetEntry(FeedTest.Test1Uri) ?? integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, _feed));
        integrationManager.AddAccessPoints(appEntry, _feed, [new AccessPoints.AppAlias {Name = aliasName}]);
        return HomeFile($".local/bin/{aliasName}");
    }

    [Fact]
    public void AppForOtherMachineDoesNotAffectAlias()
    {
        string aliasPath = AddAlias("my-alias"), alias = File.ReadAllText(aliasPath);
        var otherAppEntry = new AppEntry
        {
            InterfaceUri = FeedTest.Test2Uri,
            Name = "Test",
            Hostname = "^no-such-host$",
            AccessPoints = new() {Entries = {new AccessPoints.AppAlias {Name = "my-alias"}}}
        };

        Sync(new() {Entries = {otherAppEntry}});
        File.ReadAllText(aliasPath).Should().Be(alias, because: "Alias for other machine should not be applied");

        var appList = XmlStorage.LoadXml<AppList>(AppList.GetDefaultPath());
        appList.Entries.Should().Contain(otherAppEntry);

        // Remove app for other machine again
        appList.Entries.Remove(otherAppEntry);
        Sync(appList);
        XmlStorage.LoadXml<AppList>(AppList.GetDefaultPath()).Entries.Select(x => x.InterfaceUri).Should().Equal(FeedTest.Test1Uri);
        File.Exists(aliasPath).Should().BeTrue(because: "Alias belongs to a different app");
    }

    [Fact]
    public void ConflictKeepsAliasOfExistingApp()
    {
        string aliasPath = AddAlias("my-alias"), alias = File.ReadAllText(aliasPath);

        Assert.Throws<ConflictException>(() => Sync(new()
        {
            Entries = {new() {InterfaceUri = FeedTest.Test2Uri, Name = "Test", AccessPoints = new() {Entries = {new AccessPoints.AppAlias {Name = "my-alias"}}}}}
        }));

        File.Exists(aliasPath).Should().BeTrue(because: "Alias belongs to app that was already there before the sync");
        File.ReadAllText(aliasPath).Should().Be(alias);
        XmlStorage.LoadXml<AppList>(AppList.GetDefaultPath()).Entries.Select(x => x.InterfaceUri).Should().Equal(FeedTest.Test1Uri);
    }
}
