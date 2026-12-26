// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Services.Fetchers;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Implementations;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Contains integration tests for <see cref="UpdateApps"/>.
/// </summary>
public class UpdateAppsTest : CliCommandTestBase<UpdateApps>
{
    private static readonly ManifestDigest
        _updatedDigest = new(Sha256New: "updated"),
        _skippedDigest = new(Sha256New: "skipped"),
        _outdatedDigest = new(Sha256New: "outdated");

    private Mock<ISolver> Solver => GetMock<ISolver>();
    private Mock<IImplementationStore> Store => GetMock<IImplementationStore>();

    private static Selections SelectionsFor(FeedUri uri, ManifestDigest digest) => new()
    {
        InterfaceUri = uri,
        Command = Command.NameRun,
        Implementations = {new() {InterfaceUri = uri, ID = digest.Sha256New!, Version = new("1.0"), ManifestDigest = digest}}
    };

    /// <summary>
    /// Sets up an app list with one app that is updated and one that is not.
    /// </summary>
    private void SetupApps(bool autoUpdate = true, string? hostname = null)
    {
        new AppList
        {
            Entries =
            {
                new() {Name = "Updated", InterfaceUri = Fake.Feed1Uri},
                new() {Name = "Skipped", InterfaceUri = Fake.Feed2Uri, AutoUpdate = autoUpdate, Hostname = hostname}
            }
        }.SaveXml(AppList.GetDefaultPath());

        Solver.Setup(x => x.Solve(Fake.Feed1Uri)).Returns(() =>
        {
            Sut.FeedManager.Refresh.Should().BeTrue();
            return SelectionsFor(Fake.Feed1Uri, _updatedDigest);
        });
        GetMock<ISelectionsManager>().Setup(x => x.GetUncached(It.IsAny<IEnumerable<ImplementationSelection>>())).Returns([]);
    }

    /// <summary>
    /// Sets up an implementation store that contains an implementation for each app and one that is no longer used.
    /// </summary>
    /// <returns>A list that is filled with removed implementations.</returns>
    private List<ManifestDigest> SetupStore()
    {
        var removed = new List<ManifestDigest>();
        Store.SetupGet(x => x.Kind).Returns(ImplementationStoreKind.ReadWrite);
        Store.Setup(x => x.ListAll()).Returns([_updatedDigest, _skippedDigest, _outdatedDigest]);
        Store.Setup(x => x.Remove(It.IsAny<ManifestDigest>())).Callback(removed.Add).Returns(true);
        return removed;
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "^other-machine-that-does-not-exist$")]
    public void CleanKeepsImplementationsOfSkippedApps(bool autoUpdate, string? hostname)
    {
        SetupApps(autoUpdate, hostname);
        var removed = SetupStore();
        Solver.Setup(x => x.Solve(Fake.Feed2Uri)).Returns(() =>
        {
            Sut.Config.NetworkUse.Should().Be(NetworkLevel.Offline, because: "Skipped apps should not be updated.");
            Sut.FeedManager.Refresh.Should().BeFalse(because: "Skipped apps should not be updated.");
            return SelectionsFor(Fake.Feed2Uri, _skippedDigest);
        });

        RunAndAssert(null, ExitCode.OK, "--clean");

        removed.Should().Equal(_outdatedDigest);
    }

    [Fact]
    public void CleanIgnoresSkippedAppsThatAreNotCached()
    {
        SetupApps(autoUpdate: false);
        var removed = SetupStore();
        Solver.Setup(x => x.Solve(Fake.Feed2Uri)).Throws(new SolverException("not cached"));

        RunAndAssert(null, ExitCode.OK, "--clean");

        removed.Should().Equal(_skippedDigest, _outdatedDigest);
    }

    [Fact] // Strict mocks ensure that skipped apps are not solved and no implementations are removed.
    public void DownloadsUncachedImplementations()
    {
        SetupApps(autoUpdate: false);
        var implementation = new Implementation {ID = "updated", Version = new("1.0")};
        GetMock<ISelectionsManager>().Setup(x => x.GetUncached(It.IsAny<IEnumerable<ImplementationSelection>>())).Returns((IEnumerable<ImplementationSelection> x) => x);
        GetMock<ISelectionsManager>().Setup(x => x.GetImplementations(It.IsAny<IEnumerable<ImplementationSelection>>())).Returns([implementation]);
        GetMock<IFetcher>().Setup(x => x.Fetch(implementation));

        RunAndAssert(null, ExitCode.OK);
    }
}
