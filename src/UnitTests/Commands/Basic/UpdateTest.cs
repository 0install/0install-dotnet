// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Commands.Properties;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Feeds;
using ZeroInstall.Store.ViewModel;

namespace ZeroInstall.Commands.Basic;

/// <summary>
/// Contains integration tests for <see cref="Update"/>.
/// </summary>
public class UpdateTest : SelectionTestBase<Update>
{
    [Fact] // Ensures local Selections XMLs are correctly detected and parsed.
    public void TestNormal()
    {
        var solver = GetMock<ISolver>();

        var requirementsOld = CreateTestRequirements();
        requirementsOld.ExtraRestrictions.Remove(Fake.Feed1Uri);
        var selectionsOld = Fake.Selections;
        solver.Setup(x => x.Solve(requirementsOld)).Returns(selectionsOld);

        var requirementsNew = CreateTestRequirements();
        var selectionsNew = Fake.Selections;
        selectionsNew.Implementations[1].Version = new("2.0");
        selectionsNew.Implementations.Add(new() {InterfaceUri = Fake.SubFeed3Uri, ID = "id3", Version = new("0.1")});
        solver.Setup(x => x.Solve(requirementsNew)).Returns(selectionsNew);

        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);

        // Download uncached implementations
        ExpectFetchUncached(selectionsNew,
            new() {ID = "id1", Version = new("1.0")},
            new() {ID = "id2", Version = new("1.0")},
            new() {ID = "id3", Version = new("1.0")});

        var diffNodes = new[] {new SelectionsDiffNode(Fake.Feed2Uri)};
        GetMock<ISelectionsManager>().Setup(x => x.GetDiff(selectionsOld, selectionsNew)).Returns(diffNodes);

        RunAndAssert(diffNodes, 0,
            "http://example.com/test1.xml", "--command=command", "--os=Windows", "--cpu=i586", "--not-before=1.0", "--before=2.0", "--version-for=http://example.com/test2.xml", "2.0..!3.0");
    }

    [Fact] // Ensures outdated cached feeds that can't be solved don't prevent an update.
    public void OldSolveFails()
    {
        var selections = Fake.Selections;
        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(Fake.Feed1Uri)))
                          .Returns(() => Sut.FeedManager.Refresh ? selections : throw new SolverException("Outdated feed"));
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        ExpectListUncached(selections);

        var diffNodes = new[] {new SelectionsDiffNode(Fake.Feed1Uri, newVersion: new("1.0")), new SelectionsDiffNode(Fake.Feed2Uri, newVersion: new("1.0"))};
        GetMock<ISelectionsManager>().Setup(x => x.GetDiff(It.Is<Selections>(y => y.Implementations.Count == 0), selections)).Returns(diffNodes);

        RunAndAssert(diffNodes, ExitCode.OK, "http://example.com/test1.xml");
    }

    [Fact] // Ensures local Selections XMLs are rejected.
    public void TestRejectImportSelections()
    {
        var selections = Fake.Selections;
        using var tempFile = new TemporaryFile("0install-test-selections");
        selections.SaveXml(tempFile);
        Sut.Parse([tempFile]);
        Assert.Throws<NotSupportedException>(() => Sut.Execute());
    }

    [Fact] // Ensures the permanent version restriction of a named app is not mistaken for a change.
    public void TestNamedAppWithVersion()
    {
        var requirements = new Requirements(Fake.Feed1Uri) {Versions = new("1.0")};
        new AppList
        {
            Entries = {new() {InterfaceUri = FeedUri.FromPetName("my app"), Requirements = requirements, Name = "Test"}}
        }.SaveXml(AppList.GetDefaultPath());

        var selections = Fake.Selections;
        GetMock<ISolver>().Setup(x => x.Solve(requirements)).Returns(selections);
        GetMock<IFeedCache>().Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        ExpectListUncached(selections);
        GetMock<ISelectionsManager>().Setup(x => x.GetDiff(selections, selections)).Returns([]);

        RunAndAssert(Resources.NoUpdatesFound, ExitCode.NoChanges, "my app");
    }
}
