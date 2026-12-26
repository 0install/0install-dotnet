// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Model.Capabilities;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.DesktopIntegration.Unix;

/// <summary>
/// Contains test methods for <see cref="IntegrationManager"/> that modify the filesystem.
/// </summary>
public class IntegrationManagerFileTest() : TestWithHome(macOS: false)
{
    private static Feed CreateFeed(params Model.Capabilities.FileType[] fileTypes) => new()
    {
        Name = "Test",
        CapabilityLists = {new CapabilityList {Entries = {fileTypes}}}
    };

    private static Model.Capabilities.FileType CreateFileType(string id, params string[] extensions) => new()
    {
        ID = id,
        Verbs = {new() {Name = Verb.NameOpen}},
        Extensions = {extensions.Select(x => new FileTypeExtension {Value = x, MimeType = $"application/x-test-{x.TrimStart('.')}"})}
    };

    /// <summary>
    /// Returns the contents of all files that register applications as handlers for file types.
    /// </summary>
    private IEnumerable<string> GetHandlers()
        => Directory.GetFiles(HomeFile(".local/share/applications"), "*.desktop")
                    .Append(HomeFile(".config/mimeapps.list"))
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .Select(x => $"{x}\n{File.ReadAllText(x)}");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedUpdateKeepsDefaultHandlers(bool conflict)
    {
        using var flagDir = new TemporaryDirectory("0install-test-dir");
        string flagPath = Path.Combine(flagDir, "sub", "flag");
        Directory.CreateDirectory(Path.GetDirectoryName(flagPath)!);

        using var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new SilentTaskHandler()));

        if (conflict)
        {
            var otherFeed = CreateFeed(CreateFileType("other", ".md"));
            integrationManager.AddAccessPoints(integrationManager.AddApp(new FeedTarget(FeedTest.Test1Uri, otherFeed)), otherFeed,
                [new CapabilityRegistration(), new AccessPoints.FileType {Capability = "other"}]);
        }

        var feed = CreateFeed(CreateFileType("text", ".txt"), CreateFileType("log", ".log"));
        var appEntry = integrationManager.AddApp(new FeedTarget(FeedTest.Test2Uri, feed));
        integrationManager.AddAccessPoints(appEntry, feed,
        [
            new CapabilityRegistration(),
            new AccessPoints.FileType {Capability = "text"},
            new MockAccessPoint {ApplyFlagPath = flagPath},
            new AccessPoints.FileType {Capability = "log"}
        ]);

        var originalAppEntry = appEntry.Clone();
        var originalHandlers = GetHandlers().ToList();
        originalHandlers.Should().Contain(x => x.Contains("application/x-test-log"));

        if (!conflict) Directory.Delete(Path.GetDirectoryName(flagPath)!, recursive: true); // Make applying MockAccessPoint fail

        var updatedFeed = CreateFeed(CreateFileType("text", ".txt", ".md"), CreateFileType("log", ".log"));
        var exception = Record.Exception(() => integrationManager.UpdateApp(appEntry, updatedFeed));

        if (conflict) exception.Should().BeOfType<ConflictException>();
        else exception.Should().BeAssignableTo<IOException>();
        appEntry.Should().Be(originalAppEntry);
        GetHandlers().Should().BeEquivalentTo(originalHandlers);
    }

    [Fact]
    public void UpdateDropsIncompatibleDefaultHandlers()
    {
        using var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new SilentTaskHandler()));

        var feed = CreateFeed(CreateFileType("text", ".txt"), CreateFileType("log", ".log"));
        var appEntry = integrationManager.AddApp(new FeedTarget(FeedTest.Test2Uri, feed));
        integrationManager.AddAccessPoints(appEntry, feed, [new AccessPoints.FileType {Capability = "text"}, new AccessPoints.FileType {Capability = "log"}]);

        integrationManager.UpdateApp(appEntry, CreateFeed(CreateFileType("log", ".log", ".md")));

        appEntry.AccessPoints!.Entries.Should().Equal(new AccessPoints.FileType {Capability = "log"});
        File.ReadAllText(HomeFile(".config/mimeapps.list")).Should()
            .NotContain("application/x-test-txt").And
            .Contain("application/x-test-log").And
            .Contain("application/x-test-md");
    }

    [Fact]
    public void RemoveAppRestoresHandlers()
    {
        using var integrationManager = ExceptionUtils.Retry<UnauthorizedAccessException, IntegrationManager>( // Other processes might be competing for IntegrationManager mutex
            () => new(new Config(), new SilentTaskHandler()));

        void AddApp(FeedUri uri, string id, string extension)
        {
            var feed = CreateFeed(CreateFileType(id, extension));
            integrationManager.AddAccessPoints(integrationManager.AddApp(new FeedTarget(uri, feed)), feed,
                [new CapabilityRegistration(), new AccessPoints.FileType {Capability = id}]);
        }

        AddApp(FeedTest.Test1Uri, "other", ".md");
        var originalHandlers = GetHandlers().ToList();

        AddApp(FeedTest.Test2Uri, "text", ".txt");
        GetHandlers().Should().NotBeEquivalentTo(originalHandlers);

        integrationManager.RemoveApp(integrationManager.AppList[FeedTest.Test2Uri]);
        GetHandlers().Should().BeEquivalentTo(originalHandlers);
    }
}
