// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NDesk.Options;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Model.Preferences;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Feeds;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Contains integration tests for <see cref="AddApp"/>.
/// </summary>
[Collection("Desktop integration")]
public class AddAppTest : CliCommandTestBase<AddApp>
{
    private Mock<IFeedCache> FeedCache => GetMock<IFeedCache>();
    private Mock<ICatalogManager> CatalogManagerMock => GetMock<ICatalogManager>();

    [Fact]
    public void WithoutAlias()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, Fake.Feed1Uri.ToStringRfc()));
    }

    [Fact]
    public void ShortNameOfMachineWideNamedApp()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        Mock.Get(Sut).Setup(x => x.LoadAppList(true)).Returns(new AppList
        {
            Entries = {new() {InterfaceUri = FeedUri.FromPetName("test"), Requirements = new(Fake.Feed1Uri), Name = "MyApp"}}
        });

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "test"));

        AppList.LoadSafe().Entries.Should().ContainSingle()
               .Which.InterfaceUri.Should().Be(Fake.Feed1Uri, because: "the machine-wide app cannot be modified by per-user commands");
    }

    [Fact]
    public void WithVersion()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);
        GetMock<ISolver>()
           .Setup(x => x.Solve(new Requirements {InterfaceUri = Fake.Feed1Uri, Versions = new("1.0")}))
           .Returns(Fake.Selections);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--version=1.0", Fake.Feed1Uri.ToStringRfc()));

        FeedPreferences.LoadFor(Fake.SubFeed1Uri)["id1"]
                       .UserStability.Should().Be(Stability.Preferred);
    }

    [Fact]
    public void CommandWithoutAlias()
    {
        Assert.Throws<OptionException>(() => Sut.Parse(["--command=run", Fake.Feed1Uri.ToStringRfc()]));
    }

    [Fact]
    public void NamedAppAsTarget()
    {
        Sut.Parse(["foo", "petname:bar"]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() =>
        {
            var exception = Record.Exception(() => Sut.Execute());
            // Other processes might be competing for IntegrationManager mutex
            if (exception is UnauthorizedAccessException) throw exception;
            exception.Should().BeOfType<UriFormatException>();
        });
    }

    /// <summary>Not used by any real alias, since removing an alias is not redirected to a temporary location on all platforms.</summary>
    private const string TestName = "0install-unit-test-app";

    private void SetupNamedApp(params AppEntry[] existingEntries)
    {
        new AppList {Entries = {existingEntries}}.SaveXml(AppList.GetDefaultPath());
        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);

        // Do not modify the actual system
        var sutMock = Mock.Get(Sut);
        sutMock.Setup(x => x.EnsureIsDeployed());
        sutMock.Setup(x => x.CreateAlias(It.IsAny<AppEntry>(), It.IsAny<string>(), It.IsAny<string>()));
    }

    private static AppEntry NamedEntry() => new()
    {
        InterfaceUri = FeedUri.FromPetName(TestName),
        Requirements = new(Fake.Feed1Uri, "command1") {Versions = new("1.0")},
        Name = "MyApp",
        AccessPoints = new() {Entries = {new AppAlias {Name = TestName}}}
    };

    [Fact]
    public void NamedAppAgainUpdatesRequirements()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        SetupNamedApp(NamedEntry());

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--version=2.0", "--command=command2", TestName, Fake.Feed1Uri.ToStringRfc()));

        AppList.LoadSafe().GetEntry(TestName)!.Requirements
               .Should().Be(new Requirements(Fake.Feed1Uri, "command2") {Versions = new("2.0")});
    }

    [Fact]
    public void NamedAppAgainKeepsUnspecifiedRequirements()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        SetupNamedApp(NamedEntry());

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--version=2.0", TestName, Fake.Feed1Uri.ToStringRfc()));

        AppList.LoadSafe().GetEntry(TestName)!.Requirements
               .Should().Be(new Requirements(Fake.Feed1Uri, "command1") {Versions = new("2.0")});
    }

    [Fact]
    public void NamedAppAgainWithoutChanges()
    {
        SetupNamedApp(NamedEntry());

        Sut.Parse([TestName, Fake.Feed1Uri.ToStringRfc()]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            Sut.Execute().Should().Be(ExitCode.NoChanges));

        AppList.LoadSafe().Entries.Should().Equal(NamedEntry());
    }

    [Fact]
    public void NamedAppReplacesAliasForSameInterface()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        SetupNamedApp(new AppEntry
        {
            InterfaceUri = Fake.Feed1Uri,
            Name = "MyApp",
            AccessPoints = new() {Entries = {new AppAlias {Name = TestName, Command = "command1"}}}
        });

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--version=2.0", TestName, Fake.Feed1Uri.ToStringRfc()));

        var appList = AppList.LoadSafe();
        appList.GetEntry(TestName)!.Requirements
               .Should().Be(new Requirements(Fake.Feed1Uri, "command1") {Versions = new("2.0")}, because: "the command of the alias should be preserved");
        appList[Fake.Feed1Uri].AccessPoints!.Entries.Should().BeEmpty(because: "the alias now belongs to the named app");
        Mock.Get(Sut).Verify(x => x.CreateAlias(It.Is<AppEntry>(entry => entry.PetName == TestName), TestName, null), Times.Once);
    }

    [Fact]
    public void KioskModeOK()
    {
        Sut.Config.KioskMode = true;
        Catalog catalog = new() {Feeds = {new() {Uri = Fake.Feed1Uri, Name = "MyApp"}}};
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(catalog);

        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(Fake.Feed);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, Fake.Feed1Uri.ToStringRfc()));
    }

    [Fact]
    public void KioskModeReject()
    {
        Sut.Config.KioskMode = true;
        Catalog catalog = new();
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(catalog);
        CatalogManagerMock.Setup(x => x.GetOnline()).Returns(catalog);

        Sut.Parse([Fake.Feed1Uri.ToStringRfc()]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() =>
        {
            var exception = Record.Exception(() => Sut.Execute());
            // Other processes might be competing for IntegrationManager mutex
            if (exception is UnauthorizedAccessException) throw exception;
            exception.Should().BeOfType<WebException>();
        });
    }

    [Theory] // The short name used to initially add the app now resolves to the app itself
    [InlineData(TestName)]
    [InlineData("petname:" + TestName)]
    public void NamedAppAgainUsingOwnName(string target)
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        SetupNamedApp(NamedEntry());

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--version=2.0", TestName, target));

        AppList.LoadSafe().GetEntry(TestName)!.Requirements
               .Should().Be(new Requirements(Fake.Feed1Uri, "command1") {Versions = new("2.0")});
    }

    [Fact]
    public void NamedAppAgainRestoresMissingAlias()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        var entry = NamedEntry();
        entry.AccessPoints = null;
        SetupNamedApp(entry);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, TestName, Fake.Feed1Uri.ToStringRfc()));

        Mock.Get(Sut).Verify(x => x.CreateAlias(It.Is<AppEntry>(x => x.PetName == TestName), TestName, null), Times.Once);
    }

    private void SetupReplacedFeed()
    {
        CatalogManagerMock.Setup(x => x.TryGetCached()).Returns(new Catalog());
        var oldFeed = Fake.Feed;
        oldFeed.ReplacedBy = new() {Target = Fake.Feed2Uri};
        var newFeed = Fake.Feed;
        newFeed.Uri = Fake.Feed2Uri;
        FeedCache.Setup(x => x.GetFeed(Fake.Feed1Uri)).Returns(oldFeed);
        FeedCache.Setup(x => x.GetFeed(Fake.Feed2Uri)).Returns(newFeed);
        Handler.AnswerQuestionWith = true;
    }

    [Theory]
    [InlineData(TestName)]
    [InlineData(TestName, "http://example.com/test1.xml")]
    public void NamedAppFollowsReplacedFeed(params string[] args)
    {
        SetupNamedApp(NamedEntry());
        SetupReplacedFeed();

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, ["--offline", ..args]));

        AppList.LoadSafe().Entries.Should().ContainSingle()
               .Which.Requirements.Should().Be(new Requirements(Fake.Feed2Uri, "command1") {Versions = new("1.0")});
    }

    [Fact]
    public void NamedAppReplacesAliasForReplacedFeed()
    {
        SetupNamedApp(new AppEntry
        {
            InterfaceUri = Fake.Feed1Uri,
            Name = "MyApp",
            AccessPoints = new() {Entries = {new AppAlias {Name = TestName, Command = "command1"}}}
        });
        SetupReplacedFeed();

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "--offline", TestName, Fake.Feed1Uri.ToStringRfc()));

        AppList.LoadSafe().GetEntry(TestName)!.Requirements.Should().Be(new Requirements(Fake.Feed2Uri, "command1"));
    }

    [Fact]
    public void NamedAppWithNameOfOtherApp()
    {
        var entry = NamedEntry();
        entry.Requirements = new(Fake.Feed2Uri);
        SetupNamedApp(entry);

        Sut.Parse([TestName, Fake.Feed1Uri.ToStringRfc()]);
        ExceptionUtils.Retry<UnauthorizedAccessException>(() =>
        {
            var exception = Record.Exception(() => Sut.Execute());
            // Other processes might be competing for IntegrationManager mutex
            if (exception is UnauthorizedAccessException) throw exception;
            exception.Should().BeOfType<ConflictException>();
        });
    }
}
