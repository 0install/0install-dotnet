// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Streams;
using ZeroInstall.Model.Preferences;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Services.Native;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Implementations;

namespace ZeroInstall.Services.Solvers;

/// <summary>
/// Contains common code for testing specific <see cref="ISolver"/> implementations.
/// </summary>
public abstract class SolverTest : TestWithRedirect
{
    public static List<object[]> TestCases
    {
        get
        {
            using var stream = typeof(SolverTest).GetEmbeddedStream("test-cases.xml");
            return XmlStorage.LoadXml<TestCaseSet>(stream).TestCases.Select(x => new object[] {x}).ToList();
        }
    }

    [Theory]
    [MemberData(nameof(TestCases))]
    public void TestCase(TestCase testCase)
    {
        if (testCase.Problem == null)
        {
            testCase.Selections?.Normalize();

            this.Invoking(x => x.Solve(testCase.Feeds, testCase.Requirements)
                                .Should().Be(testCase.Selections, testCase.ToString()))
                .Should().NotThrow(testCase.ToString());
        }
        else
        {
            this.Invoking(x => x.Solve(testCase.Feeds, testCase.Requirements))
                .Should().Throw<SolverException>(testCase.ToString()) /*.WithMessage(testCase.Problem)*/;
        }
    }

    [Fact]
    public void CustomFeedReference()
    {
        var interfaceUri = new FeedUri("http://example.com/prog1.xml");
        new InterfacePreferences
        {
            Uri = interfaceUri,
            Feeds = {new() {Source = new("http://example.com/prog2.xml")}}
        }.SaveFor(interfaceUri);

        var actual = Solve(
            feeds:
            [
                new Feed
                {
                    Uri = interfaceUri,
                    Name = "prog1",
                    Elements = {new Implementation {Version = new("1.0"), ID = "app1", Commands = {new() {Name = Command.NameRun, Path = "test-app1"}}}}
                },
                new Feed
                {
                    Uri = new("http://example.com/prog2.xml"),
                    Name = "prog2",
                    Elements = {new Implementation {Version = new("2.0"), ID = "app2", Commands = {new() {Name = Command.NameRun, Path = "test-app2"}}}}
                }
            ],
            requirements: new Requirements(interfaceUri, Command.NameRun));

        actual.Should().Be(new Selections
        {
            InterfaceUri = interfaceUri,
            Command = Command.NameRun,
            Implementations =
            {
                new()
                {
                    InterfaceUri = interfaceUri,
                    FromFeed = new("http://example.com/prog2.xml"),
                    Version = new("2.0"),
                    Stability = Stability.Testing,
                    ID = "app2",
                    Commands = {new() {Name = Command.NameRun, Path = "test-app2"}}
                }
            }
        });
    }

    [Theory]
    [InlineData(Importance.Essential)]
    [InlineData(Importance.Recommended)]
    public void DependenciesOfUnusedCommandIgnored(Importance importance)
    {
        FeedUri appUri = new("http://example.com/app.xml"), libUri = new("http://example.com/lib.xml"), otherUri = new("http://example.com/other.xml");
        Dependency Unsatisfiable() => new() {InterfaceUri = otherUri, Versions = new("99.0..")};

        var actual = Solve(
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
                            Version = new("2.0"),
                            ID = "app2",
                            Commands = {new() {Name = Command.NameRun, Path = "app"}},
                            Dependencies =
                            {
                                Unsatisfiable(),
                                new() {InterfaceUri = libUri, Importance = importance, Bindings = {new ExecutableInVar {Name = "TOOL", Command = "tool"}}}
                            }
                        },
                        new Implementation
                        {
                            Version = new("1.0"),
                            ID = "app1",
                            Commands = {new() {Name = Command.NameRun, Path = "app"}},
                            Dependencies = {new() {InterfaceUri = libUri}}
                        }
                    }
                },
                new Feed
                {
                    Uri = libUri,
                    Name = "lib",
                    Elements = {new Implementation {Version = new("1.0"), ID = "lib1", Commands = {new() {Name = "tool", Path = "tool", Dependencies = {Unsatisfiable()}}}}}
                },
                new Feed
                {
                    Uri = otherUri,
                    Name = "other",
                    Elements = {new Implementation {Version = new("1.0"), ID = "other1"}}
                }
            ],
            requirements: new Requirements(appUri, Command.NameRun));

        actual.Implementations.Select(x => x.ID).Should().BeEquivalentTo("app1", "lib1");
    }

    [Fact]
    public void ExtraRestrictions()
    {
        var actual = Solve(
            feeds:
            [
                new Feed
                {
                    Uri = new("http://example.com/prog.xml"),
                    Name = "prog1",
                    Elements =
                    {
                        new Implementation {Version = new("1.0"), ID = "app1", Commands = {new() {Name = Command.NameRun, Path = "test-app1"}}},
                        new Implementation {Version = new("2.0"), ID = "app2", Commands = {new() {Name = Command.NameRun, Path = "test-app2"}}}
                    }
                }
            ],
            requirements: new Requirements(new("http://example.com/prog.xml"), Command.NameRun)
            {
                ExtraRestrictions = {{new("http://example.com/prog.xml"), new VersionRange("..!2.0")}}
            });

        actual.Should().Be(new Selections
        {
            InterfaceUri = new("http://example.com/prog.xml"),
            Command = Command.NameRun,
            Implementations =
            {
                new()
                {
                    InterfaceUri = new("http://example.com/prog.xml"),
                    Version = new("1.0"),
                    Stability = Stability.Testing,
                    ID = "app1",
                    Commands = {new() {Name = Command.NameRun, Path = "test-app1"}}
                }
            }
        });
    }

    [Fact]
    public void CombinedVersionExclusions()
    {
        FeedUri appUri = new("http://example.com/app.xml"), libUri = new("http://example.com/lib.xml");

        var actual = Solve(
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
                            Dependencies = {new() {InterfaceUri = libUri, Versions = new("!1.0")}}
                        }
                    }
                },
                new Feed
                {
                    Uri = libUri,
                    Name = "lib",
                    Elements =
                    {
                        new Implementation {Version = new("0.9"), ID = "lib0"},
                        new Implementation {Version = new("1.0"), ID = "lib1"},
                        new Implementation {Version = new("2.0"), ID = "lib2"}
                    }
                }
            ],
            requirements: new Requirements(appUri, Command.NameRun) {ExtraRestrictions = {{libUri, new VersionRange("!2.0")}}});

        actual.Implementations.Select(x => x.ID).Should().BeEquivalentTo("app1", "lib0");
    }

    [Fact]
    public void SourceOnlyAppliesToRoot()
    {
        FeedUri appUri = new("http://example.com/app.xml"), compilerUri = new("http://example.com/compiler.xml");

        var actual = Solve(
            feeds:
            [
                new Feed
                {
                    Uri = appUri,
                    Name = "app",
                    Elements =
                    {
                        new Implementation {Version = new("1.0"), ID = "app-src", Architecture = new(OS.All, Cpu.Source), Commands = {new() {Name = Command.NameCompile, Runner = new() {InterfaceUri = compilerUri}}}}
                    }
                },
                new Feed
                {
                    Uri = compilerUri,
                    Name = "compiler",
                    Elements =
                    {
                        new Implementation {Version = new("2.0"), ID = "compiler-src", Architecture = new(OS.All, Cpu.Source), Commands = {new() {Name = Command.NameRun, Path = "compiler"}}},
                        new Implementation {Version = new("1.0"), ID = "compiler-bin", Architecture = Architecture.CurrentSystem, Commands = {new() {Name = Command.NameRun, Path = "compiler"}}}
                    }
                }
            ],
            requirements: new Requirements(appUri, Command.NameCompile, new(OS.All, Cpu.Source)));

        actual.Implementations.Select(x => x.ID).Should().BeEquivalentTo("app-src", "compiler-bin");
    }

    [Theory]
    [InlineData(Cpu.Source, Command.NameCompile)]
    [InlineData(Cpu.All, Command.NameRun)]
    public void SourceDependency(Cpu rootCpu, string rootCommand)
    {
        FeedUri appUri = new("http://example.com/app.xml"), libUri = new("http://example.com/lib.xml"), toolUri = new("http://example.com/tool.xml");

        var actual = Solve(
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
                            Architecture = new(OS.All, rootCpu),
                            Commands = {new() {Name = rootCommand, Path = "app"}},
                            Dependencies = {new() {InterfaceUri = libUri, Source = true}}
                        }
                    }
                },
                new Feed
                {
                    Uri = libUri,
                    Name = "lib",
                    Elements =
                    {
                        new Implementation {Version = new("2.0"), ID = "lib-bin"},
                        new Implementation {Version = new("1.0"), ID = "lib-src", Architecture = new(OS.All, Cpu.Source), Dependencies = {new() {InterfaceUri = toolUri}}}
                    }
                },
                new Feed
                {
                    Uri = toolUri,
                    Name = "tool",
                    Elements =
                    {
                        new Implementation {Version = new("2.0"), ID = "tool-src", Architecture = new(OS.All, Cpu.Source)},
                        new Implementation {Version = new("1.0"), ID = "tool-bin"}
                    }
                }
            ],
            requirements: new Requirements(appUri, rootCommand, new(OS.All, rootCpu)));

        actual.Implementations.Select(x => x.ID).Should().BeEquivalentTo("app1", "lib-src", "tool-bin");
    }

    [Fact]
    public void SourceAndBinaryOfSameInterface()
    {
        FeedUri appUri = new("http://example.com/app.xml"), libUri = new("http://example.com/lib.xml"), otherUri = new("http://example.com/other.xml");

        // Selections can only hold a single implementation per interface
        this.Invoking(x => x.Solve(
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
                            Dependencies = {new() {InterfaceUri = libUri, Source = true}, new() {InterfaceUri = otherUri}}
                        }
                    }
                },
                new Feed
                {
                    Uri = otherUri,
                    Name = "other",
                    Elements = {new Implementation {Version = new("1.0"), ID = "other1", Dependencies = {new() {InterfaceUri = libUri}}}}
                },
                new Feed
                {
                    Uri = libUri,
                    Name = "lib",
                    Elements =
                    {
                        new Implementation {Version = new("1.0"), ID = "lib-src", Architecture = new(OS.All, Cpu.Source)},
                        new Implementation {Version = new("1.0"), ID = "lib-bin"}
                    }
                }
            ],
            requirements: new Requirements(appUri, Command.NameRun))).Should().Throw<SolverException>();
    }

    protected Selections Solve(IEnumerable<Feed> feeds, Requirements requirements)
    {
        var feedLookup = feeds.ToDictionary(
            keySelector: feed => feed.Uri,
            elementSelector: feed =>
            {
                feed.Normalize(feed.Uri);
                return feed;
            });

        var feedManagerMock = new Mock<IFeedManager>();
        feedManagerMock.Setup(x => x[It.IsAny<FeedUri>()]).Returns((FeedUri feedUri) =>
        {
            if (feedLookup.TryGetValue(feedUri, out var feed)) return feed;
            else throw new WebException($"Unable to fetch {feedUri}.");
        });
        feedManagerMock.Setup(x => x.GetPreferences(It.IsAny<FeedUri>()))
                       .Returns(new FeedPreferences());

        var candidateProvider = new SelectionCandidateProvider(new Config(), feedManagerMock.Object, Mock.Of<IImplementationStore>(), new CompositePackageManager([]));
        return BuildSolver(candidateProvider).Solve(requirements);
    }

    protected abstract ISolver BuildSolver(ISelectionCandidateProvider candidateProvider);
}
