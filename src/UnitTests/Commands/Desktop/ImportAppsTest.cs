// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;
using ZeroInstall.Store.Feeds;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Contains integration tests for <see cref="ImportApps"/>.
/// </summary>
[Collection("Desktop integration")]
public class ImportAppsTest : CliCommandTestBase<ImportApps>
{
    [Fact]
    public void NamedAppIsDownloaded()
    {
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        var uri = FeedUri.FromPetName("test");
        using var importFile = new TemporaryFile("0install-test-import");
        new AppList
        {
            Entries = {new() {InterfaceUri = uri, Requirements = new(Fake.Feed1Uri), Name = "MyApp"}}
        }.SaveXml(importFile);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, importFile));

        AppList.LoadSafe().ContainsEntry("test").Should().BeTrue();
        Mock.Get(Sut).Verify(x => x.BackgroundDownload(uri), Times.Once);
    }
}
