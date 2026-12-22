// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Model.Capabilities;
using ZeroInstall.Services.Executors;
using ZeroInstall.Services.Solvers;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Contains integration tests for <see cref="RemoveApp"/>.
/// </summary>
[Collection("Desktop integration")]
public class RemoveAppTest : CliCommandTestBase<RemoveApp>
{
    private static AppEntry NamedEntry(string petName) => new()
    {
        InterfaceUri = FeedUri.FromPetName(petName),
        Requirements = new(Fake.Feed1Uri, "command") {Versions = new("1.0")},
        Name = "MyApp",
        CapabilityLists = {new() {OS = Architecture.CurrentSystem.OS, Entries = {new RemoveHook {ID = "hook", Command = "remove"}}}}
    };

    [Fact]
    public void RemoveHookUsesRequirementsOfNamedApp()
    {
        new AppList {Entries = {NamedEntry("app1")}}.SaveXml(AppList.GetDefaultPath());

        var selections = Fake.Selections;
        GetMock<ISolver>().Setup(x => x.Solve(new Requirements(Fake.Feed1Uri, "remove") {Versions = new("1.0")})).Returns(selections);
        var envBuilderMock = GetMock<IEnvironmentBuilder>();
        GetMock<IExecutor>().Setup(x => x.Inject(selections, null)).Returns(envBuilderMock.Object);
        envBuilderMock.SetupFluent(x => x.AddArguments())
                      .Setup(x => x.Start()).Returns((Process)null);

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "app1"));

        AppList.LoadSafe().Entries.Should().BeEmpty();
    }

    [Fact]
    public void NamedAppInOtherScope()
    {
        var unnamedEntry = new AppEntry {InterfaceUri = Fake.Feed1Uri, Name = "MyApp"};
        new AppList {Entries = {unnamedEntry}}.SaveXml(AppList.GetDefaultPath());
        Mock.Get(Sut).Setup(x => x.LoadAppList(true)).Returns(new AppList {Entries = {NamedEntry("app1")}});

        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.NoChanges, "app1"));

        AppList.LoadSafe().Entries.Should().Equal([unnamedEntry], because: "an unrelated app for the same feed must not be removed");
    }

    [Fact]
    public void RemoveHookSkippedWhileFeedIsUsedByOtherApp()
    {
        new AppList {Entries = {NamedEntry("app1"), NamedEntry("app2")}}.SaveXml(AppList.GetDefaultPath());

        // Strict mocks cause any attempt to solve for or run the hook to fail
        ExceptionUtils.Retry<UnauthorizedAccessException>(() => // Other processes might be competing for IntegrationManager mutex
            RunAndAssert(null, ExitCode.OK, "app1"));

        AppList.LoadSafe().Entries.Should().Equal(NamedEntry("app2"));
    }
}
