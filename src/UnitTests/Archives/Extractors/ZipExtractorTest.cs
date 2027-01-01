// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExtractLargeCentralDirectory(bool seekable)
    {
        string dir = string.Join("/", Enumerable.Repeat(new string('x', 200), 4));
        var stream = BuildZip([
            ("executable", "executable", Convert.ToInt32("100755", 8)),
            ("symlink", "executable", Convert.ToInt32("120755", 8)),
            ..Enumerable.Range(0, 4000).Select(i => ($"{dir}/{i}", "", Convert.ToInt32("100644", 8)))
        ]);
        stream.Length.Should().BeGreaterThan(2 * 3 * 1024 * 1024, because: "the central directory should be about half of the archive");

        var manifest = ExtractZip(seekable ? stream : new NonSeekableStream(stream));

        manifest[""]["executable"].Should().BeOfType<ManifestExecutableFile>();
        manifest[""]["symlink"].Should().Be(Symlink("executable"));
        manifest[dir].Should().HaveCount(4000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // Info-ZIP on Linux uses UTF-8 without setting the flag
    public void ExtractUtf8Names(bool unicodeFlag)
    {
        const string name = "\u00fc\u4e2d.sh";
        var manifest = ExtractZip(BuildZip(name, Encoding.UTF8, unicodeFlag));
        manifest[""].Should().ContainSingle()
                    .Which.Should().Match<KeyValuePair<string, ManifestElement>>(x => x.Key == name && x.Value is ManifestExecutableFile);
    }

    [Fact]
    public void ExtractNonUtf8Names()
    {
        var rawBytes = Encoding.GetEncoding("iso-8859-1"); // Maps chars 1:1 to bytes
        var manifest = ExtractZip(BuildZip("\u0081.sh", rawBytes, unicodeFlag: false));
        manifest[""].Keys.Should().Equal("\u00fc.sh"); // 0x81 is \u00fc in CP437
    }

    private static Stream BuildZip(string name, Encoding encoding, bool unicodeFlag)
    {
        var stream = new MemoryStream();
        using (var zipStream = new ZipOutputStream(stream, StringCodec.FromEncoding(encoding)) {IsStreamOwner = false})
        {
            zipStream.PutNextEntry(new(name)
            {
                Size = 0,
                IsUnicodeText = unicodeFlag,
                HostSystem = (int)HostSystemID.Unix,
                ExternalFileAttributes = ZipExtractor.DefaultAttributes | ZipExtractor.ExecuteAttributes
            });
        }
        stream.Position = 0;
        return stream;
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
