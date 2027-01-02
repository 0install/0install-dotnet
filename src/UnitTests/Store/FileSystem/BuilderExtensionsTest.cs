// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using NanoByte.Common.Streams;
using ZeroInstall.FileSystem;
using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Store.FileSystem;

/// <summary>
/// Ensures that the Unix-style paths used in feeds are handled correctly on all platforms.
/// </summary>
public class BuilderExtensionsTest : IDisposable
{
    private const string Data = "data";
    private static Stream DataStream => Data.ToStream();

    private readonly TemporaryDirectory _tempDir = new("0install-unit-test-impl");
    private readonly ManifestBuilder _manifestBuilder = new(ManifestFormat.Sha1New);
    private readonly DirectoryBuilder _builder;

    public BuilderExtensionsTest()
    {
        _builder = new DirectoryBuilder(_tempDir, _manifestBuilder);
    }

    public void Dispose() => _tempDir.Dispose();

    [Fact]
    public void AddSingleFile()
    {
        _builder.AddFile(new SingleFile {Href = new("http://example.com/file"), Destination = "dir/sub/file"}, DataStream);

        VerifyFiles("dir/sub/file");
    }

    [Fact]
    public void RemoveFile()
    {
        AddFiles("dir/sub/file1", "dir/sub/file2");
        _builder.Remove(new RemoveStep {Path = "dir/sub/file1"});

        VerifyFiles("dir/sub/file2");
    }

    [Fact]
    public void RemoveDirectory()
    {
        AddFiles("dir/sub1/file", "dir/sub2/file");
        _builder.Remove(new RemoveStep {Path = "dir/sub1"});

        VerifyFiles("dir/sub2/file");
    }

    [Fact]
    public void RenameFile()
    {
        AddFiles("dir/sub/file");
        _builder.Rename(new RenameStep {Source = "dir/sub/file", Destination = "dir/sub/file2"});

        VerifyFiles("dir/sub/file2");
    }

    [Fact]
    public void RenameTopLevelFileIntoDirectory()
    {
        AddFiles("file");
        _builder.Rename(new RenameStep {Source = "file", Destination = "dir/sub/file"});

        VerifyFiles("dir/sub/file");
    }

    [Fact]
    public void RenameDirectory()
    {
        AddFiles("dir/sub1/file");
        _builder.Rename(new RenameStep {Source = "dir/sub1", Destination = "dir/sub2"});

        VerifyFiles("dir/sub2/file");
    }

    [Theory]
    [InlineData("other/sub/file2", "other/sub/file2")]
    [InlineData(null, "dir/sub/file")]
    public void CopyFromFile(string? destination, string expected)
    {
        using var sourceDir = BuildSource();
        _builder.CopyFrom(new CopyFromStep {Source = "dir/sub/file", Destination = destination}, sourceDir, new SilentTaskHandler());

        VerifyFiles(expected);
    }

    [Fact]
    public void CopyFromDirectory()
    {
        using var sourceDir = BuildSource();
        _builder.CopyFrom(new CopyFromStep {Source = "dir/sub", Destination = "other/sub2"}, sourceDir, new SilentTaskHandler());

        VerifyFiles("other/sub2/file");
    }

    [Fact]
    public void BuildDirectory()
    {
        _builder.BuildDirectory("dir/sub").AddFile("file", DataStream, modifiedTime: 0);

        VerifyFiles("dir/sub/file");
    }

    [Fact]
    public void NativePathsOnWindows()
    {
        Assert.SkipUnless(WindowsUtils.IsWindows, "Backslashes are only directory separators on Windows");

        AddFiles("dir/file1", "dir/file2");
        _builder.Remove(new RemoveStep {Path = @"dir\file1"});
        _builder.Rename(new RenameStep {Source = @"dir\file2", Destination = @"dir\file3"});
        _builder.AddFile(new SingleFile {Href = new("http://example.com/file"), Destination = @"dir\file4"}, DataStream);

        VerifyFiles("dir/file3", "dir/file4");
    }

    [Fact]
    public void BackslashIsOrdinaryCharacterOnUnix()
    {
        Assert.SkipUnless(UnixUtils.IsUnix, "Backslashes are directory separators on Windows");

        AddFiles(@"dir\file1", "dir/file1");
        _builder.Remove(new RemoveStep {Path = @"dir\file1"});
        _builder.AddFile(new SingleFile {Href = new("http://example.com/file"), Destination = @"dir\file2"}, DataStream);

        VerifyFiles(@"dir\file2", "dir/file1");
    }

    private void AddFiles(params string[] unixPaths)
    {
        foreach (string path in unixPaths)
            _builder.AddFile(Paths.ToNative(path), DataStream, modifiedTime: 0);
    }

    private static TemporaryDirectory BuildSource()
    {
        var dir = new TemporaryDirectory("0install-unit-test-source");
        new TestRoot
        {
            new TestDirectory("dir")
            {
                new TestDirectory("sub")
                {
                    new TestFile("file") {Contents = Data, LastWrite = 0}
                }
            }
        }.Build(dir);
        return dir;
    }

    /// <summary>
    /// Ensures that the manifest contains exactly the specified files and matches the content of the directory on disk.
    /// </summary>
    private void VerifyFiles(params string[] unixPaths)
    {
        _manifestBuilder.Manifest
                        .SelectMany(dir => dir.Value.Keys.Select(file => dir.Key == "" ? file : $"{dir.Key}/{file}"))
                        .Should().BeEquivalentTo(unixPaths);
        _manifestBuilder.Manifest[""].Keys.Should().NotContain(x => x.Contains('/'), because: "directories should not be part of file names");

        var diskManifest = new ManifestBuilder(ManifestFormat.Sha1New);
        new ReadDirectory(_tempDir, diskManifest).Run(TestContext.Current.CancellationToken);
        diskManifest.Manifest.ToString().Should().Be(_manifestBuilder.Manifest.ToString());
    }
}
