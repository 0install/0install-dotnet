// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Linq.Expressions;
using NanoByte.Common.Native;
using NanoByte.Common.Streams;
using ZeroInstall.FileSystem;
using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Store.FileSystem;

public class ReadDirectoryTest : IDisposable
{
    private readonly TemporaryDirectory _tempDir = new("0install-test");

    public void Dispose() => _tempDir.Dispose();

    [Fact]
    public void FromFileSystem()
    {
        new TestRoot
        {
            new TestDirectory("subdir")
            {
                new TestFile("normal"),
                new TestFile("executable") {IsExecutable = true},
                new TestSymlink("symlink", "normal")
            }
        }.Build(_tempDir);

        var mock = new Mock<IForwardOnlyBuilder>();
        new ReadDirectory(_tempDir, mock.Object).Run(TestContext.Current.CancellationToken);

        mock.Verify(x => x.AddDirectory("subdir"));
        mock.Verify(x => x.AddFile(Path.Combine("subdir", "normal"), It.IsAny<Stream>(), TestFile.DefaultLastWrite, false));
        mock.Verify(x => x.AddFile(Path.Combine("subdir", "executable"), It.IsAny<Stream>(), TestFile.DefaultLastWrite, true));
        mock.Verify(x => x.AddSymlink(Path.Combine("subdir", "symlink"), "normal"));
    }

    [Fact]
    public void FromManifest()
    {
        Assert.SkipWhen(UnixUtils.IsUnix, "Manifest file is only used to detect executable bits and symlinks on non-Unix file systems");

        new TestRoot
        {
            new TestDirectory("subdir")
            {
                new TestFile("normal") {IsExecutable = true}, // This executable bit should be ignored because the manifest file takes precedence
                new TestFile("executable"),
                new TestFile("symlink") {Contents = "normal"}
            }
        }.Build(_tempDir);

        new Manifest(ManifestFormat.Sha1New)
        {
            ["subdir"] =
            {
                ["normal"] = new ManifestNormalFile("", TestFile.DefaultLastWrite, 0),
                ["executable"] = new ManifestExecutableFile("", TestFile.DefaultLastWrite, 0),
                ["symlink"] = new ManifestSymlink("", 0)
            }
        }.Save(Path.Combine(_tempDir, Manifest.ManifestFile));

        var mock = new Mock<IForwardOnlyBuilder>();
        new ReadDirectory(_tempDir, mock.Object).Run(TestContext.Current.CancellationToken);

        mock.Verify(x => x.AddDirectory("subdir"));
        mock.Verify(x => x.AddFile(Path.Combine("subdir", "normal"), It.IsAny<Stream>(), TestFile.DefaultLastWrite, false));
        mock.Verify(x => x.AddFile(Path.Combine("subdir", "executable"), It.IsAny<Stream>(), TestFile.DefaultLastWrite, true));
        mock.Verify(x => x.AddSymlink(Path.Combine("subdir", "symlink"), "normal"));
    }

    [Fact]
    public void DetectHardlinks()
    {
        new TestRoot {new TestFile("a")}.Build(_tempDir);
        FileUtils.CreateHardlink(Path.Combine(_tempDir, "b"), Path.Combine(_tempDir, "a"));

        var mock = new Mock<IForwardOnlyBuilder>();
        new ReadDirectory(_tempDir, mock.Object).Run(TestContext.Current.CancellationToken);

        // Exactly one regular file and one hardlink should be emitted
        Expression<Func<string, bool>> IsAOrB = p => p == "a" || p == "b";
        mock.Verify(x => x.AddFile(It.Is(IsAOrB), It.IsAny<Stream>(), TestFile.DefaultLastWrite, false), Times.Once);
        mock.Verify(x => x.AddHardlink(It.Is(IsAOrB), It.Is(IsAOrB), false), Times.Once);

        // Ensure the hardlink path and target are not the same file
        mock.Verify(x => x.AddHardlink("a", "a", false), Times.Never);
        mock.Verify(x => x.AddHardlink("b", "b", false), Times.Never);
    }

    /// <summary>
    /// Ensures reading back an implementation results in the manifest it was built with, even if Windows stores symlink targets with backslashes.
    /// </summary>
    [Fact]
    public void SymlinkTargetSeparators()
    {
        var expected = new ManifestBuilder(ManifestFormat.Sha256New);
        var builder = new DirectoryBuilder(_tempDir, expected);
        builder.AddDirectory("dir");
        builder.AddDirectory(Path.Combine("dir", "subdir"));
        builder.AddSymlink("dir-link", "dir/subdir");
        builder.AddFile(Path.Combine("dir", "file"), "data".ToStream(), 0);
        builder.AddSymlink("file-link", "dir/file");

        var actual = new ManifestBuilder(ManifestFormat.Sha256New);
        new ReadDirectory(_tempDir, actual).Run(TestContext.Current.CancellationToken);

        actual.Manifest.ToString().Should().Be(expected.Manifest.ToString());
    }

    /// <summary>
    /// Ensures targets of NTFS symlinks that were not created by Zero Install are converted to Unix-style paths.
    /// </summary>
    [Fact]
    public void SymlinkTargetWithBackslashes()
    {
        Assert.SkipUnless(WindowsUtils.IsWindows, "Backslashes are only directory separators on Windows");

        Directory.CreateDirectory(Path.Combine(_tempDir, "dir", "subdir"));
        File.WriteAllText(Path.Combine(_tempDir, "dir", "file"), "data");
        try
        {
            FileUtils.CreateSymlink(Path.Combine(_tempDir, "dir-link"), @"dir\subdir");
            FileUtils.CreateSymlink(Path.Combine(_tempDir, "file-link"), @"dir\file");
        }
        catch (NotAdminException)
        {
            Assert.Skip("Cannot test NTFS symlinks due to insufficient privileges");
        }

        var mock = new Mock<IForwardOnlyBuilder>();
        new ReadDirectory(_tempDir, mock.Object).Run(TestContext.Current.CancellationToken);

        mock.Verify(x => x.AddSymlink("dir-link", "dir/subdir"));
        mock.Verify(x => x.AddSymlink("file-link", "dir/file"));
    }

    [Fact]
    public void SubDir()
    {
        new TestRoot
        {
            new TestFile("root-file"),
            new TestDirectory("subdir")
            {
                new TestFile("sub-file") { IsExecutable = true }
            }
        }.Build(_tempDir);

        var mock = new Mock<IForwardOnlyBuilder>();
        new ReadDirectory(_tempDir, mock.Object, subDir: "subdir").Run(TestContext.Current.CancellationToken);

        mock.Verify(x => x.AddFile("sub-file", It.IsAny<Stream>(), TestFile.DefaultLastWrite, true));
        mock.VerifyNoOtherCalls();
    }
}
