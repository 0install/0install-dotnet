// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Store.Feeds;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Contains integration tests for <see cref="ImportApps"/>.
/// </summary>
[Collection("Desktop integration")]
public class ImportAppsTest : CliCommandTestBase<ImportApps>
{
    private readonly TemporaryFile _importFile = new("0install-test-import");

    public override void Dispose()
    {
        _importFile.Dispose();
        base.Dispose();
    }

    [Fact]
    public void WithoutAccessPoints()
    {
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        new AppList {Entries = {new() {Name = "MyApp", InterfaceUri = Fake.Feed1Uri}}}.SaveXml(_importFile);

        Sut.Parse(["--no-download", _importFile]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            Sut.Execute().Should().Be(ExitCode.OK));

        AppList.LoadSafe().Entries.Select(x => x.InterfaceUri).Should().Equal(Fake.Feed1Uri);
    }

    [Fact]
    public void WithAccessPointsRequiresDeployedInstance()
    {
        using var applyFlag = new TemporaryFlagFile("0install-test-flag");
        new AppList
        {
            Entries =
            {
                new() {Name = "Other", InterfaceUri = Fake.Feed2Uri},
                new() {Name = "MyApp", InterfaceUri = Fake.Feed1Uri, AccessPoints = new() {Entries = {new MockAccessPoint {ApplyFlagPath = applyFlag}}}}
            }
        }.SaveXml(_importFile);

        Sut.Parse(["--no-download", _importFile]);
        Sut.Invoking(x => x.Execute()).Should().Throw<NotSupportedException>(because: "Tests run in portable mode.");

        applyFlag.Set.Should().BeFalse();
        AppList.LoadSafe().Entries.Should().BeEmpty(because: "The check should happen before any apps are added.");
    }

    [Fact]
    public void KeepsExistingApp()
    {
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        var existing = new AppEntry {Name = "MyApp", InterfaceUri = Fake.Feed1Uri, AutoUpdate = false, AccessPoints = new() {Entries = {new MockAccessPoint {ID = "id1"}}}};
        new AppList {Entries = {existing}}.SaveXml(AppList.GetDefaultPath());
        new AppList {Entries = {new() {Name = "MyApp", InterfaceUri = Fake.Feed1Uri}}}.SaveXml(_importFile);

        Sut.Parse(["--no-download", _importFile]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            Sut.Execute().Should().Be(ExitCode.OK));

        AppList.LoadSafe().Entries.Should().Equal(existing);
    }

    [Fact]
    public void NamedAppIsDownloaded()
    {
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        var uri = FeedUri.FromPetName("test");
        new AppList
        {
            Entries = {new() {InterfaceUri = uri, Requirements = new(Fake.Feed1Uri), Name = "MyApp"}}
        }.SaveXml(_importFile);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, _importFile));

        AppList.LoadSafe().ContainsEntry("test").Should().BeTrue();
        Mock.Get(Sut).Verify(x => x.BackgroundDownload(uri), Times.Once);
    }
}
