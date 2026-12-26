// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ICSharpCode.SharpZipLib.Zip;
using NanoByte.Common.Streams;
using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Archives.Extractors;

public class ZipExtractorTest : ArchiveExtractorTestBase
{
    protected override string MimeType => Archive.MimeTypeZip;

    [Fact]
    public void Extract()
    {
        Test(
            "testArchive.zip",
            new Manifest(ManifestFormat.Sha1New)
            {
                [""] =
                {
                    ["symlink"] = Symlink("subdir1/regular")
                },
                ["subdir1"] =
                {
                    ["regular"] = Normal("regular\n")
                },
                ["subdir2"] =
                {
                    ["executable"] = Executable("executable\n")
                }
            });
    }

    [Fact]
    public void ExtractSubDir()
    {
        Test(
            "testArchive.zip",
            new Manifest(ManifestFormat.Sha1New)
            {
                [""] =
                {
                    ["regular"] = Normal("regular\n")
                }
            },
            subDir: "subdir1");
    }

    [Fact]
    public void ExtractSubDirEmpty()
    {
        Test(
            "testArchive.zip",
            new Manifest(ManifestFormat.Sha1New),
            subDir: "subdir1/regular"); // subDir should only match directories, not files
    }

    [Theory]
    [InlineData("020644")] // Character device
    [InlineData("060644")] // Block device
    [InlineData("100644")] // Regular file
    [InlineData("000644")] // Unspecified
    public void ExtractNonSymlink(string mode)
    {
        var manifest = ExtractZip(BuildZip(("file", "content", Convert.ToInt32(mode, 8))));
        manifest[""]["file"].Should().BeOfType<ManifestNormalFile>();
    }

    private static Manifest ExtractZip(Stream stream)
    {
        var builder = new ManifestBuilder(ManifestFormat.Sha1New);
        new ZipExtractor(new SilentTaskHandler()).Extract(builder, stream);
        return builder.Manifest;
    }

    /// <summary>
    /// Builds a ZIP archive with entries created on a Unix system.
    /// </summary>
    private static Stream BuildZip(params IEnumerable<(string name, string content, int mode)> entries)
    {
        var stream = new MemoryStream();
        using (var zipStream = new ZipOutputStream(stream) {IsStreamOwner = false})
        {
            foreach ((string name, string content, int mode) in entries)
            {
                var data = content.ToStream();
                zipStream.PutNextEntry(new(name)
                {
                    Size = data.Length,
                    HostSystem = (int)HostSystemID.Unix,
                    ExternalFileAttributes = mode << 16
                });
                data.WriteTo(zipStream);
            }
        }
        stream.Position = 0;
        return stream;
    }
}
