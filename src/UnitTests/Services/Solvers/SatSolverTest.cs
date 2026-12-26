// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Model.Selection;

namespace ZeroInstall.Services.Solvers;

/// <summary>
/// Runs test methods for <see cref="SatSolver"/>.
/// </summary>
public class SatSolverTest : SolverTest
{
    protected override ISolver BuildSolver(ISelectionCandidateProvider candidateProvider)
        => new SatSolver(candidateProvider);

    [Fact]
    public void RecommendedDependencyPicksCandidateWithBoundCommand()
    {
        var selections = SolveRecommendedCommand(
            new Implementation {Version = new("2.0"), ID = "lib2"},
            new Implementation {Version = new("1.0"), ID = "lib1", Commands = {new() {Name = "tool", Path = "tool"}}});

        var lib = selections.GetImplementation(new("http://example.com/lib.xml"));
        lib!.ID.Should().Be("lib1");
        lib.ContainsCommand("tool").Should().BeTrue();
    }

    [Fact]
    public void RecommendedDependencyDroppedIfBoundCommandMissing()
        => SolveRecommendedCommand(new Implementation {Version = new("2.0"), ID = "lib2"})
          .Implementations.Should().ContainSingle().Which.ID.Should().Be("app1");

    private Selections SolveRecommendedCommand(params Implementation[] libImplementations)
    {
        FeedUri appUri = new("http://example.com/app.xml"), libUri = new("http://example.com/lib.xml");
        return Solve(
            feeds:
            [
                new Feed
                {
                    Uri = appUri,
                    Name = "app",
                    Elements =
                    {
                        new Implementation
                        {
                            Version = new("1.0"),
                            ID = "app1",
                            Commands = {new() {Name = Command.NameRun, Path = "app"}},
                            Dependencies =
                            {
                                new()
                                {
                                    InterfaceUri = libUri,
                                    Importance = Importance.Recommended,
                                    Bindings = {new ExecutableInVar {Name = "TOOL", Command = "tool"}}
                                }
                            }
                        }
                    }
                },
                new Feed {Uri = libUri, Name = "lib", Elements = {libImplementations}}
            ],
            requirements: new Requirements(appUri, Command.NameRun));
    }
}
