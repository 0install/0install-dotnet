// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Model.Capabilities;
using ZeroInstall.Services;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.DesktopIntegration;

/// <summary>
/// Contains test methods for <see cref="IntegrationManager"/>.
/// </summary>
[Collection("Desktop integration")]
public sealed class IntegrationManagerTest : TestWithRedirect
{
    private readonly IntegrationManager _integrationManager;

    // ReSharper disable once ConvertConstructorToMemberInitializers
    public IntegrationManagerTest()
    {
        _integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new MockTaskHandler()));
    }

    public override void Dispose()
    {
        _integrationManager.Dispose();
        base.Dispose();
    }

    [Fact]
    public void AddApp()
    {
        var capabilityList = CapabilityListTest.CreateTestCapabilityList();
        var target = new FeedTarget(FeedTest.Test1Uri, new Feed {Name = "Test", CapabilityLists = {capabilityList}});
        _integrationManager.AddApp(target);

        _integrationManager.AppList.Entries
                           .Should().Equal(new AppEntry {InterfaceUri = FeedTest.Test1Uri, Name = target.Feed.Name, CapabilityLists = {capabilityList}});

        _integrationManager.Invoking(x => x.AddApp(target))
                           .Should().Throw<InvalidOperationException>(because: "Do not allow adding applications to AppList more than once.");
    }

    [Fact]
    public void AddAppByName()
    {
        var capabilityList = CapabilityListTest.CreateTestCapabilityList();
        var feed = new Feed {Name = "Test", CapabilityLists = {capabilityList}};
        var requirements = new Requirements {InterfaceUri = FeedTest.Test1Uri, Command = "main"};

        var entry = _integrationManager.AddApp("hello", requirements, feed);

        entry.PetName.Should().Be("hello");
        entry.InterfaceUri.Should().Be(FeedUri.FromPetName("hello"));
        entry.Requirements.Should().Be(requirements);
        entry.EffectiveRequirements.InterfaceUri.Should().Be(FeedTest.Test1Uri);
        entry.Name.Should().Be("Test");

        _integrationManager.Invoking(x => x.AddApp("hello", requirements, feed))
                           .Should().Throw<InvalidOperationException>(because: "Pet-names must be unique.");

        // Two pet-names against the same feed are allowed.
        _integrationManager.Invoking(x => x.AddApp("hello2", requirements, feed)).Should().NotThrow();
    }

    [Fact]
    public void AddAppByNameConflictsWithAlias()
    {
        _integrationManager.AppList.Entries.Add(new()
        {
            InterfaceUri = FeedTest.Test2Uri,
            Name = "Other",
            AccessPoints = new() {Entries = {new AppAlias {Name = "hello"}}}
        });

        _integrationManager.Invoking(x => x.AddApp("hello", new Requirements {InterfaceUri = FeedTest.Test1Uri}, new Feed {Name = "Test"}))
                           .Should().Throw<ConflictException>();
    }

    [Fact]
    public void AliasConflictsWithAppName()
    {
        _integrationManager.AddApp("hello", new Requirements {InterfaceUri = FeedTest.Test1Uri}, new Feed {Name = "Test"});
        var otherEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test2Uri, new Feed {Name = "Other"}));

        _integrationManager.Invoking(x => x.AddAccessPoints(otherEntry, new Feed {Name = "Other"}, [new AppAlias {Name = "hello"}]))
                           .Should().Throw<ConflictException>();
    }

    [Fact]
    public void AddAppByNameRejectsInvalid()
        => _integrationManager.Invoking(x => x.AddApp("bad/name", new Requirements {InterfaceUri = FeedTest.Test1Uri}, new Feed {Name = "Test"}))
                              .Should().Throw<IOException>();

    [Fact]
    public void RemoveApp()
    {
        var target = new FeedTarget(FeedTest.Test1Uri, new Feed {Name = "Test"});
        var appEntry = _integrationManager.AddApp(target);

        // Inject access point into AppEntry (without running integration)
        using var unapplyFlag = new TemporaryFlagFile("0install-test-flag");
        appEntry.AccessPoints = new() {Entries = {new MockAccessPoint {UnapplyFlagPath = unapplyFlag}}};

        _integrationManager.RemoveApp(appEntry);
        _integrationManager.AppList.Entries.Should().BeEmpty();

        unapplyFlag.Set.Should().BeTrue(because: "Access points should be unapplied when their AppEntry is removed");
        _integrationManager.Invoking(x => x.RemoveApp(appEntry))
                           .Should().NotThrow(because: "Allow multiple removals of applications.");
    }

    [Fact]
    public void AddAccessPoints()
    {
        var capabilityList = CapabilityListTest.CreateTestCapabilityList();
        var feed1 = new Feed {Name = "Test", CapabilityLists = {capabilityList}};
        var feed2 = new Feed {Name = "Test", CapabilityLists = {capabilityList}};
        using var applyFlag1 = new TemporaryFlagFile("0install-test-flag");
        using var applyFlag2 = new TemporaryFlagFile("0install-test-flag");
        var accessPoints1 = new AccessPoint[] {new MockAccessPoint {ID = "id1", Capability = "my_ext1", ApplyFlagPath = applyFlag1}};
        var accessPoints2 = new AccessPoint[] {new MockAccessPoint {ID = "id2", Capability = "my_ext2", ApplyFlagPath = applyFlag2}};

        var appEntry1 = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, feed1));
        _integrationManager.AddAccessPoints(appEntry1, feed1, accessPoints1);
        _integrationManager.AppList.Entries.Count.Should().Be(1, because: "Should implicitly create missing AppEntries");
        applyFlag1.Set.Should().BeTrue(because: "Should apply AccessPoint");
        applyFlag1.Set = false;

        _integrationManager.Invoking(x => x.AddAccessPoints(appEntry1, feed1, accessPoints1))
                           .Should().NotThrow(because: "Duplicate access points should be silently reapplied");
        applyFlag1.Set.Should().BeTrue(because: "Duplicate access points should be silently reapplied");

        _integrationManager.AddAccessPoints(appEntry1, feed1, accessPoints2);
        applyFlag2.Set = false;

        var appEntry2 = _integrationManager.AddApp(new FeedTarget(FeedTest.Test2Uri, feed2));
        _integrationManager.Invoking(x => x.AddAccessPoints(appEntry2, feed2, accessPoints2))
                           .Should().Throw<ConflictException>(because: "Should prevent access point conflicts");
        applyFlag2.Set.Should().BeFalse(because: "Should prevent access point conflicts");
    }

    [Fact]
    public void RemoveAccessPoints()
    {
        var capabilityList = CapabilityListTest.CreateTestCapabilityList();
        var testApp = new Feed {Name = "Test", CapabilityLists = {capabilityList}};

        using var unapplyFlag = new TemporaryFlagFile("0install-test-flag");
        var accessPoint = new MockAccessPoint {ID = "id1", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag};

        // Inject access point into AppEntry (without running integration)
        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, testApp));
        appEntry.AccessPoints = new() {Entries = {accessPoint}};

        _integrationManager.RemoveAccessPoints(appEntry, [accessPoint]);
        _integrationManager.AppList.Entries[0].AccessPoints!.Entries.Should().BeEmpty();

        unapplyFlag.Set.Should().BeTrue(because: "Unapply() should be called");

        _integrationManager.Invoking(x => x.RemoveAccessPoints(appEntry, [accessPoint]))
                           .Should().NotThrow(because: "Allow multiple removals of access points.");
    }

    [Fact]
    public void UpdateApp()
    {
        var capabilityList = new CapabilityList
        {
            OS = Architecture.CurrentSystem.OS,
            Entries = {new Model.Capabilities.FileType {ID = "my_ext1"}, new Model.Capabilities.FileType {ID = "my_ext2"}}
        };
        var feed = new Feed {Name = "Test 1", CapabilityLists = {capabilityList}};
        var accessPoints = new AccessPoint[] {new MockAccessPoint {ID = "id1", Capability = "my_ext1"}};

        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, feed));
        _integrationManager.AddAccessPoints(appEntry, feed, accessPoints);
        _integrationManager.AppList.Entries[0].AccessPoints!.Entries
                           .Should().Equal(accessPoints, because: "All access points should be applied.");

        // Modify feed
        feed.Name = "Test 2";
        capabilityList.Entries.RemoveLast();

        _integrationManager.UpdateApp(appEntry, feed);
        appEntry.Name.Should().Be("Test 2");
        _integrationManager.AppList.Entries[0].AccessPoints!.Entries
                           .Should().Equal([accessPoints[0]], because: "Only the first access point should be left.");
    }

    [Fact]
    public void UpdateAppConflict()
    {
        using var unapplyFlag = new TemporaryFlagFile("0install-test-flag");
        var feed = new Feed {Name = "Test 1", CapabilityLists = {new CapabilityList {Entries = {new Model.Capabilities.FileType {ID = "my_ext1"}}}}};

        var otherAppEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, feed));
        _integrationManager.AddAccessPoints(otherAppEntry, feed, [new MockAccessPoint {ID = "id1", Capability = "my_ext1"}]);

        // Inject conflicting access point into AppEntry (without running integration)
        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test2Uri, feed));
        appEntry.AccessPoints = new()
        {
            Entries =
            {
                new MockAccessPoint {ID = "id2", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag},
                new MockAccessPoint {ID = "id1", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag},
                new MockAccessPoint {ID = "id3", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag}
            }
        };
        var originalAppEntry = appEntry.Clone();

        _integrationManager.Invoking(x => x.UpdateApp(appEntry, new Feed {Name = "Test 2", CapabilityLists = {feed.CapabilityLists[0]}}))
                           .Should().Throw<ConflictException>();
        appEntry.Should().Be(originalAppEntry, because: "Failed update should not change anything");
        unapplyFlag.Set.Should().BeFalse(because: "Conflict should be detected before unapplying anything");
    }

    [Fact]
    public void UpdateAppRollback()
    {
        using var applyFlag1 = new TemporaryFlagFile("0install-test-flag");
        using var applyFlag2 = new TemporaryFlagFile("0install-test-flag");
        using var applyFlag3 = new TemporaryFlagFile("0install-test-flag");
        var feed = new Feed {Name = "Test 1", CapabilityLists = {new CapabilityList {Entries = {new Model.Capabilities.FileType {ID = "my_ext1"}}}}};

        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, feed));
        _integrationManager.AddAccessPoints(appEntry, feed,
        [
            new MockAccessPoint {ID = "id1", Capability = "my_ext1", ApplyFlagPath = applyFlag1},
            new MockAccessPoint {ID = "id2", Capability = "my_ext1", ApplyFlagPath = applyFlag2},
            new MockAccessPoint {ID = "id3", Capability = "my_ext1", ApplyFlagPath = applyFlag3}
        ]);
        var originalAppEntry = appEntry.Clone();
        applyFlag1.Set = applyFlag3.Set = false;

        // Make applying the second access point fail
        applyFlag2.Set = false;
        Directory.CreateDirectory(applyFlag2);

        _integrationManager.Invoking(x => x.UpdateApp(appEntry, new Feed {Name = "Test 2", CapabilityLists = {new CapabilityList {Entries = {new Model.Capabilities.FileType {ID = "my_ext1"}, new Model.Capabilities.FileType {ID = "my_ext2"}}}}}))
                           .Should().Throw<Exception>().Which.Should().Match(x => x is IOException || x is UnauthorizedAccessException);
        appEntry.Should().Be(originalAppEntry, because: "Failed update should be rolled back");
        applyFlag1.Set.Should().BeTrue(because: "Access point should be reapplied");
        applyFlag3.Set.Should().BeTrue(because: "Access point should be reapplied even though the update failed before reaching it");
    }

    [Fact]
    public void RemoveForOtherMachine()
    {
        using var unapplyFlag = new TemporaryFlagFile("0install-test-flag");
        var accessPoint1 = new MockAccessPoint {ID = "id1", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag};
        var accessPoint2 = new MockAccessPoint {ID = "id2", Capability = "my_ext1", UnapplyFlagPath = unapplyFlag};
        var feed = new Feed {Name = "Test", CapabilityLists = {new CapabilityList {Entries = {new Model.Capabilities.FileType {ID = "my_ext1"}}}}};

        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, feed));
        appEntry.Hostname = "^no-such-host$";
        appEntry.AccessPoints = new() {Entries = {accessPoint1, accessPoint2}};

        _integrationManager.RemoveAccessPoints(appEntry, [accessPoint1]);
        appEntry.AccessPoints.Entries.Should().Equal(accessPoint2);
        unapplyFlag.Set.Should().BeFalse(because: "Access point was never applied on this machine");

        _integrationManager.RemoveApp(appEntry);
        _integrationManager.AppList.Entries.Should().BeEmpty();
        unapplyFlag.Set.Should().BeFalse(because: "Access point was never applied on this machine");
    }

    [Fact]
    public void UpdateAppForOtherMachine()
    {
        using var applyFlag = new TemporaryFlagFile("0install-test-flag");
        using var unapplyFlag = new TemporaryFlagFile("0install-test-flag");
        var compatible = new MockAccessPoint {ID = "id1", Capability = "my_ext1", ApplyFlagPath = applyFlag, UnapplyFlagPath = unapplyFlag};
        var incompatible = new MockAccessPoint {ID = "id2", Capability = "my_ext2", ApplyFlagPath = applyFlag, UnapplyFlagPath = unapplyFlag};
        var otherOS = Architecture.CurrentSystem.OS == OS.Windows ? OS.Linux : OS.Windows;

        Feed CreateFeed(string name, params string[] capabilityIDs) => new()
        {
            Name = name,
            CapabilityLists = {new CapabilityList {OS = otherOS, Entries = {capabilityIDs.Select(x => new Model.Capabilities.FileType {ID = x})}}}
        };

        var appEntry = _integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, CreateFeed("Test 1", "my_ext1", "my_ext2")));
        appEntry.Hostname = "^no-such-host$";
        appEntry.AccessPoints = new() {Entries = {new CapabilityRegistration(), compatible, incompatible, new AppAlias {Name = "my-alias"}}};

        var updatedFeed = CreateFeed("Test 2", "my_ext1");
        _integrationManager.UpdateApp(appEntry, updatedFeed);

        appEntry.Name.Should().Be("Test 2");
        appEntry.CapabilityLists.Should().Equal(updatedFeed.CapabilityLists);
        appEntry.AccessPoints.Entries.Should().Equal([new CapabilityRegistration(), compatible, new AppAlias {Name = "my-alias"}],
            because: "Only access points that have become incompatible should be dropped");
        applyFlag.Set.Should().BeFalse(because: "Access points should not be applied on this machine");
        unapplyFlag.Set.Should().BeFalse(because: "Access points were never applied on this machine");
    }

    [Fact]
    public void Repair()
    {
        var target = new FeedTarget(FeedTest.Test1Uri, new Feed {Name = "Test"});
        var appEntry = _integrationManager.AddApp(target);

        using var applyFlag = new TemporaryFlagFile("0install-test-flag");
        // Inject access point into AppEntry (without running integration)
        appEntry.AccessPoints = new() {Entries = {new MockAccessPoint {ApplyFlagPath = applyFlag}}};
        _integrationManager.Repair(_ => new Feed {Name = "Test"});

        applyFlag.Set.Should().BeTrue(because: "Access points should be reapplied");
    }
}
