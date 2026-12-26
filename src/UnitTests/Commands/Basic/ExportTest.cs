// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NDesk.Options;
using ZeroInstall.Commands.Properties;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Feeds;
using ZeroInstall.Store.Implementations;

namespace ZeroInstall.Commands.Basic;

/// <summary>
/// Contains integration tests for <see cref="Export"/>.
/// </summary>
public class ExportTest : SelectionTestBase<Export>
{
    private readonly TemporaryDirectory _destination = new("0install-test-export");
    private readonly TemporaryFile _feedFile = new("0install-test-feed");
    private readonly TemporaryDirectory _implDir = new("0install-test-impl");

    public override void Dispose()
    {
        _implDir.Dispose();
        _feedFile.Dispose();
        _destination.Dispose();
        base.Dispose();
    }

    public override void ShouldRejectTooManyArgs()
        => Assert.Throws<OptionException>(() => Sut.Parse(["http://example.com/test1.xml", _destination, "arg1"]));

    [Fact] // Ensures the final selections are exported if downloading causes a refresh that changes them.
    public void ExportsSelectionsAfterRefresh()
    {
        var selectionsOld = Fake.Selections;
        var selectionsNew = Fake.Selections;
        selectionsNew.Implementations[0].Version = new("2.0");
        selectionsNew.Implementations[0].ManifestDigest = new(Sha256: "456");
        selectionsNew.Implementations[1].InterfaceUri = selectionsNew.Implementations[1].FromFeed = Fake.SubFeed3Uri;
        selectionsNew.Implementations[1].ManifestDigest = new(Sha256: "xyz");

        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(Fake.Feed1Uri)))
                          .Returns(() => Sut.FeedManager.Refresh ? selectionsNew : selectionsOld);
        ExpectListUncached(selectionsOld, new Implementation {ID = "id1", Version = new("1.0")});
        ExpectFetchUncached(selectionsNew, new Implementation {ID = "id1", Version = new("2.0")});

        ExpectReadFeeds();
        ExpectReadImplementations();

        RunAndAssert(string.Format(Resources.AllComponentsExported, "MyApp", _destination), ExitCode.OK,
            "http://example.com/test1.xml", _destination);

        GetFileNames("content").Should().BeEquivalentTo(
            Fake.Feed1Uri.Escape(), Fake.SubFeed1Uri.Escape(), Fake.SubFeed3Uri.Escape(),
            "sha256=456.tgz", "sha256=xyz.tgz");
    }

    [Fact] // Ensures uncached implementations are neither downloaded nor exported. The strict mocks reject any access to the fetcher or store.
    public void NoImplementations()
    {
        var selections = Fake.Selections;
        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(Fake.Feed1Uri))).Returns(selections);
        ExpectListUncached(selections, new Implementation {ID = "id1", Version = new("1.0")});
        ExpectReadFeeds();

        RunAndAssert(string.Format(Resources.AllComponentsExported, "MyApp", _destination), ExitCode.OK,
            "--no-implementations", "http://example.com/test1.xml", _destination);

        GetFileNames("content").Should().BeEquivalentTo(
            Fake.Feed1Uri.Escape(), Fake.SubFeed1Uri.Escape(), Fake.Feed2Uri.Escape(), Fake.SubFeed2Uri.Escape());
    }

    [Fact] // Ensures Zero Install itself is downloaded and exported, even if the app is already cached.
    public void IncludeZeroInstall()
    {
        var selfUri = new FeedUri(Config.DefaultSelfUpdateUri);
        var selfSelections = new Selections
        {
            InterfaceUri = selfUri,
            Command = Command.NameRun,
            Implementations = {new() {InterfaceUri = selfUri, ID = "self", ManifestDigest = new(Sha256: "self"), Version = new("3.0")}}
        };

        // Return a new instance each time, because the command adds the Zero Install selections to it
        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(Fake.Feed1Uri))).Returns(() => Fake.Selections);
        ExpectListUncached(Fake.Selections);
        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(selfUri))).Returns(selfSelections);
        ExpectFetchUncached(selfSelections, new Implementation {ID = "self", Version = new("3.0")});
        ExpectReadFeeds();
        ExpectReadImplementations();

        RunAndAssert(string.Format(Resources.AllComponentsExported, "MyApp", _destination), ExitCode.OK,
            "--include-zero-install", "http://example.com/test1.xml", _destination);

        GetFileNames("content").Should().BeEquivalentTo(
            Fake.Feed1Uri.Escape(), Fake.SubFeed1Uri.Escape(), Fake.Feed2Uri.Escape(), Fake.SubFeed2Uri.Escape(), selfUri.Escape(),
            "sha256=123.tgz", "sha256=abc.tgz", "sha256=self.tgz");
    }

    [Theory] // Ensures the import script matches the OS the export is intended for rather than the current OS.
    [InlineData(OS.Windows, "import.cmd")]
    [InlineData(OS.Linux, "import.sh")]
    public void ImportScriptForTargetOS(OS os, string expectedScript)
    {
        var requirements = new Requirements(Fake.Feed1Uri, architecture: new(os));
        var selections = Fake.Selections;
        GetMock<ISolver>().Setup(x => x.Solve(requirements)).Returns(selections);
        ExpectListUncached(selections);
        ExpectReadFeeds();

        RunAndAssert(string.Format(Resources.AllComponentsExported, "MyApp", _destination), ExitCode.OK,
            "--no-implementations", $"--os={os}", "http://example.com/test1.xml", _destination);

        GetFileNames().Should().Equal(expectedScript);
    }

    private void ExpectReadFeeds()
    {
        var feedCacheMock = GetMock<IFeedCache>();
        feedCacheMock.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        feedCacheMock.Setup(x => x.GetPath(It.IsAny<FeedUri>())).Returns(_feedFile);
        feedCacheMock.Setup(x => x.GetSignatures(It.IsAny<FeedUri>())).Returns([]);
    }

    private void ExpectReadImplementations()
        => GetMock<IImplementationStore>().Setup(x => x.GetPath(It.IsAny<ManifestDigest>())).Returns(_implDir);

    private IEnumerable<string?> GetFileNames(string subDir = "")
        => Directory.GetFiles(Path.Combine(_destination, subDir)).Select(Path.GetFileName);
}
