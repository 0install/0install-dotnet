// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Model.Preferences;
using ZeroInstall.Model.Selection;
using ZeroInstall.Store.Feeds;

namespace ZeroInstall.Commands;

/// <summary>
/// Contains test methods for <see cref="PinUtils"/>.
/// </summary>
public class PinUtilsTest : TestWithRedirect
{
    private static Feed CreateFeed(FeedUri uri, params FeedReference[] references)
    {
        var feed = Fake.Feed;
        feed.Uri = uri;
        feed.Feeds.Add(references);
        return feed;
    }

    private static void AddToCache(Feed feed)
    {
        Directory.CreateDirectory(FeedCaches.DefaultPath);
        feed.SaveXml(Path.Combine(FeedCaches.DefaultPath, feed.Uri!.Escape()));
    }

    private static void Pin(FeedUri feedUri)
    {
        PinUtils.Pin(new ImplementationSelection {InterfaceUri = Fake.Feed1Uri, FromFeed = feedUri, ID = "id1", Version = new("1.0")});
        GetStability(feedUri).Should().Be(Stability.Preferred);
    }

    private static Stability GetStability(FeedUri feedUri)
        => FeedPreferences.LoadFor(feedUri)["id1"].UserStability;

    private static void PinAndUnpin(FeedUri feedUri)
    {
        Pin(feedUri);
        PinUtils.Unpin(Fake.Feed1Uri);
        GetStability(feedUri).Should().Be(Stability.Unset);
    }

    [Fact]
    public void MainFeed() => PinAndUnpin(Fake.Feed1Uri);

    [Fact]
    public void PackageImplementation() => PinAndUnpin(new(FeedUri.FromDistributionPrefix + Fake.Feed1Uri));

    [Fact]
    public void SubFeed()
    {
        AddToCache(CreateFeed(Fake.Feed1Uri, new FeedReference {Source = Fake.SubFeed1Uri}));

        PinAndUnpin(Fake.SubFeed1Uri);
    }

    [Fact] // Pinning may have been done for a different architecture or language than the current one.
    public void SubFeedForOtherPlatform()
    {
        AddToCache(CreateFeed(Fake.Feed1Uri,
            new FeedReference {Source = Fake.SubFeed1Uri, Architecture = new(OS.Solaris, Cpu.Ppc)},
            new FeedReference {Source = Fake.SubFeed2Uri, Languages = {"eo"}}));

        PinAndUnpin(Fake.SubFeed1Uri);
        PinAndUnpin(Fake.SubFeed2Uri);
    }

    [Fact]
    public void NestedAndCyclicSubFeeds()
    {
        AddToCache(CreateFeed(Fake.Feed1Uri, new FeedReference {Source = Fake.SubFeed1Uri}));
        AddToCache(CreateFeed(Fake.SubFeed1Uri, new FeedReference {Source = Fake.SubFeed2Uri}));
        AddToCache(CreateFeed(Fake.SubFeed2Uri, new FeedReference {Source = Fake.Feed1Uri}));

        PinAndUnpin(Fake.SubFeed2Uri);
    }

    [Fact]
    public void AdditionalFeed()
    {
        new InterfacePreferences {Uri = Fake.Feed1Uri, Feeds = {new() {Source = Fake.SubFeed1Uri}}}.SaveFor(Fake.Feed1Uri);
        AddToCache(CreateFeed(Fake.SubFeed1Uri, new FeedReference {Source = Fake.SubFeed2Uri}));

        PinAndUnpin(Fake.SubFeed1Uri);
        PinAndUnpin(Fake.SubFeed2Uri);
    }

    [Fact]
    public void AdditionalFeedMissingFile()
    {
        using var tempDir = new TemporaryDirectory("0install-test-feed");
        var missingFeedUri = new FeedUri(Path.Combine(tempDir, "missing.xml"));
        new InterfacePreferences {Uri = Fake.Feed1Uri, Feeds = {new() {Source = missingFeedUri}}}.SaveFor(Fake.Feed1Uri);

        PinAndUnpin(missingFeedUri);
    }

    [Fact]
    public void NativeFeed()
    {
        string path = Locations.GetSaveDataPath("0install.net", isFile: true, "native_feeds", Fake.Feed1Uri.PrettyEscape());
        CreateFeed(Fake.Feed1Uri, new FeedReference {Source = Fake.SubFeed1Uri}).SaveXml(path);

        PinAndUnpin(new(path));
        PinAndUnpin(Fake.SubFeed1Uri);
    }

    [Fact]
    public void SitePackage()
    {
        string path = Locations.GetSaveDataPath("0install.net", isFile: true,
            resource: ["site-packages", ..Fake.Feed1Uri.EscapeComponent(), "xyz", "0install", "feed.xml"]);
        CreateFeed(Fake.Feed1Uri).SaveXml(path);

        PinAndUnpin(new(path));
    }

    [Fact]
    public void KeepOtherPreferences()
    {
        AddToCache(CreateFeed(Fake.Feed1Uri, new FeedReference {Source = Fake.SubFeed1Uri}));
        FeedPreferences.UpdateFor(Fake.SubFeed1Uri, x => x["id1"].UserStability = Stability.Buggy);
        Pin(Fake.SubFeed2Uri);

        PinUtils.Unpin(Fake.Feed1Uri);

        GetStability(Fake.SubFeed1Uri).Should().Be(Stability.Buggy);
        GetStability(Fake.SubFeed2Uri).Should().Be(Stability.Preferred, because: "Not a feed for this interface");
    }

    [Fact] // The solver only sets FromFeed for implementations that do not come from the main feed.
    public void PinWithoutFromFeed()
    {
        PinUtils.Pin(new ImplementationSelection {InterfaceUri = Fake.Feed1Uri, ID = "id1", Version = new("1.0")});
        GetStability(Fake.Feed1Uri).Should().Be(Stability.Preferred);
    }
}
