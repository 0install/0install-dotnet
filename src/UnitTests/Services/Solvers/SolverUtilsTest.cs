// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Model.Selection;

namespace ZeroInstall.Services.Solvers;

/// <summary>
/// Contains test methods for <see cref="SolverUtils"/>.
/// </summary>
public class SolverUtilsTest
{
    [Fact]
    public void AddLegacyMainCommand()
    {
        var interfaceUri = new FeedUri("http://test/feed.xml");
        var selection = new ImplementationSelection([]) {ID = "test", Version = new("1.0"), InterfaceUri = interfaceUri};

        var command = selection.AddCommand(
            new Requirements(interfaceUri, Command.NameRun),
            new Implementation {ID = "test", Version = new("1.0"), Main = "test.exe"});

        command.Should().NotBeNull();
        command!.Name.Should().Be(Command.NameRun);
        command.Path.Should().Be("test.exe");
        selection.Commands.Should().ContainSingle().Which.Should().BeSameAs(command);
    }

    [Fact]
    public void AddMissingCommandReturnsNull()
    {
        var interfaceUri = new FeedUri("http://test/feed.xml");
        var selection = new ImplementationSelection([]) {ID = "test", Version = new("1.0"), InterfaceUri = interfaceUri};

        selection.AddCommand(
            new Requirements(interfaceUri, Command.NameRun),
            new Implementation {ID = "test", Version = new("1.0")}).Should().BeNull();
        selection.Commands.Should().BeEmpty();
    }

    [Fact]
    public void GetNormalizedAlternativesFillsInDefaultValues()
    {
        var requirements = new Requirements(new FeedUri("http://test/feed.xml")).ForCurrentSystem();
        requirements.Should().Be(new Requirements(new FeedUri("http://test/feed.xml"), Command.NameRun, Architecture.CurrentSystem) {Languages = {CultureInfo.CurrentUICulture}});
    }
}
