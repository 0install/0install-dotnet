// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ICSharpCode.SharpZipLib.Zip;
using NanoByte.Common.Streams;
using NanoByte.Common.Values;
using ZeroInstall.FileSystem;
using ZeroInstall.Store.FileSystem;

namespace ZeroInstall.Archives.Builders;

/// <summary>
/// Contains test methods for <see cref="ZipBuilder"/>.
/// </summary>
public class ZipBuilderTest : ArchiveBuilderTestBase
{
    protected override IArchiveBuilder NewBuilder(Stream stream) => new ZipBuilder(stream);

    protected override void AddElements(IForwardOnlyBuilder builder)
    {
        builder.AddFile("normal", TestFile.DefaultContents.ToStream(), TestFile.DefaultLastWrite);
        builder.AddFile("executable", TestFile.DefaultContents.ToStream(), TestFile.DefaultLastWrite, executable: true);
        builder.AddSymlink("symlink", target: "abc");
        builder.AddDirectory("dir");
        builder.AddFile(Path.Combine("dir", "sub"), TestFile.DefaultContents.ToStream(), TestFile.DefaultLastWrite);
    }

    [Fact]
    public void Test()
    {
        using var archive = new ZipFile(GetArchiveStream());

        var normal = archive[0];
        normal.Name.Should().Be("normal");
        normal.IsFile.Should().BeTrue();
        normal.DateTime.Should().Be(TestFile.DefaultLastWrite);
        GetUnixMode(normal).Should().Be("644");

        var executable = archive[1];
        executable.Name.Should().Be("executable");
        executable.IsFile.Should().BeTrue();
        executable.DateTime.Should().Be(TestFile.DefaultLastWrite);
        GetUnixMode(executable).Should().Be("755");

        var symlink = archive[2];
        symlink.Name.Should().Be("symlink");
        GetUnixMode(symlink).Should().Be("120644");

        var directory = archive[3];
        directory.Name.Should().Be("dir/");
        directory.IsDirectory.Should().BeTrue();

        var sub = archive[4];
        sub.Name.Should().Be("dir/sub");
        sub.IsFile.Should().BeTrue();
        sub.DateTime.Should().Be(TestFile.DefaultLastWrite);
        GetUnixMode(sub).Should().Be("644");
    }

    /// <summary>
    /// Returns the Unix file type and permissions of a ZIP entry in octal notation.
    /// </summary>
    private static string GetUnixMode(ZipEntry entry)
    {
        entry.HostSystem.Should().Be((int)HostSystemID.Unix);
        return Convert.ToString((entry.ExternalFileAttributes >> 16) & 0xFFFF, toBase: 8);
    }
}
