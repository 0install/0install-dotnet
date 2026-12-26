// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Security.Cryptography;
using NanoByte.Common.Streams;
using ZeroInstall.Store.FileSystem;
using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Archives.Extractors;

public abstract class ArchiveExtractorTestBase
{
    protected abstract string MimeType { get; }

    private static readonly DateTime _defaultTimestamp = new(2000, 1, 1, 12, 0, 0);

    protected static ManifestNormalFile Normal(string content, DateTime? timestamp = null)
        => new(content.Hash(SHA1.Create()), (timestamp ?? _defaultTimestamp), content.Length);

    protected static ManifestExecutableFile Executable(string content, DateTime? timestamp = null)
        => new(content.Hash(SHA1.Create()), (timestamp ?? _defaultTimestamp), content.Length);

    protected static ManifestSymlink Symlink(string destination)
        => new(destination.Hash(SHA1.Create()), destination.Length);

    protected void Test(string embeddedFile, Manifest expected, string? subDir = null)
    {
        using var stream = typeof(ArchiveExtractorTestBase).GetEmbeddedStream(embeddedFile);
        var builder = new ManifestBuilder(expected.Format);
        ArchiveExtractor.For(MimeType, new SilentTaskHandler())
                        .Extract(builder, new NonSeekableStream(stream), subDir);

        builder.Manifest.Should().BeEquivalentTo(expected);
    }

    /// <summary>
    /// Ensures that an exception thrown by <see cref="IForwardOnlyBuilder.AddFile"/> is passed on rather than causing the extraction to hang.
    /// </summary>
    protected async Task TestBuilderError(Stream stream)
    {
        var exception = new IOException("There is not enough space on the disk.");
        var builder = new Mock<IBuilder>();
        builder.Setup(x => x.AddFile(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<UnixTime>(), It.IsAny<bool>()))
               .Throws(exception);

        var extract = Task.Run(() => ArchiveExtractor.For(MimeType, new SilentTaskHandler())
                                                     .Extract(builder.Object, stream));
        var completed = await Task.WhenAny(extract, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        completed.Should().BeSameAs(extract, because: "extraction should fail rather than hang");
        (await Record.ExceptionAsync(() => extract)).Should().BeSameAs(exception);
    }

    [Fact]
    public void ExtractInvalidData()
    {
        try
        {
            var extractor = ArchiveExtractor.For(MimeType, new SilentTaskHandler());
            extractor.Invoking(x => x.Extract(new ManifestBuilder(ManifestFormat.Sha1New), new MemoryStream([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16])))
                     .Should().Throw<IOException>();
        }
        catch (NotSupportedException)
        {
            Assert.SkipWhen(true, "Archive type not supported on this platform");
        }
    }
}
