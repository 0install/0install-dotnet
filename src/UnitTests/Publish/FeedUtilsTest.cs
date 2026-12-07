// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Streams;
using ZeroInstall.Store.Trust;

namespace ZeroInstall.Publish;

/// <summary>
/// Contains test methods for <see cref="FeedUtils"/>.
/// </summary>
public class FeedUtilsTest : TestWithMocks
{
    /// <summary>
    /// Ensures <see cref="FeedUtils.SignFeed"/> produces valid feed files.
    /// </summary>
    [Fact]
    public void SignFeed()
    {
        var feed = new Feed {Name = "Test"};
        const string passphrase = "passphrase123";
        var signature = new byte[] {1, 2, 3};
        var secretKey = new OpenPgpSecretKey(KeyID: 123, new OpenPgpFingerprint([1, 2, 3]), UserID: "user");

        var openPgpMock = GetMock<IOpenPgp>();
        openPgpMock.Setup(x => x.Sign(It.IsAny<ArraySegment<byte>>(), secretKey, passphrase))
                   .Returns(signature);

        string signedFeed;
        using (var stream = new MemoryStream())
        {
            feed.SaveXml(stream);
            FeedUtils.SignFeed(stream, secretKey, passphrase, openPgpMock.Object);
            signedFeed = stream.ReadToString();
        }

        string expectedFeed;
        using (var stream = new MemoryStream())
        {
            feed.SaveXml(stream);
            expectedFeed = $"{stream.ReadToString()}{Store.Feeds.FeedUtils.SignatureBlockStart}{Convert.ToBase64String(signature)}\n{Store.Feeds.FeedUtils.SignatureBlockEnd}";
        }

        signedFeed.Should().Be(expectedFeed, because: "Feed should remain unchanged except for appended XML signatre");
    }

    /// <summary>
    /// Ensures <see cref="FeedUtils.GetKey"/> identifies the key even if the subkey used for the existing signature has been revoked.
    /// </summary>
    [Fact]
    public void GetKeyErrorSignature()
    {
        const long subkeyID = 456;
        var secretKey = new OpenPgpSecretKey(KeyID: 123, new OpenPgpFingerprint([1, 2, 3]), UserID: "user");

        var openPgpMock = GetMock<IOpenPgp>();
        openPgpMock.Setup(x => x.Verify(It.IsAny<ArraySegment<byte>>(), It.IsAny<byte[]>())).Returns([new ErrorSignature(subkeyID)]);
        openPgpMock.Setup(x => x.GetPrimaryKeyID(subkeyID)).Returns(secretKey.KeyID);
        openPgpMock.Setup(x => x.ListSecretKeys()).Returns([secretKey]);

        using var file = new TemporaryFile("0install-test-feed");
        File.WriteAllText(file, $"<feed/>\n{Store.Feeds.FeedUtils.SignatureBlockStart}{Convert.ToBase64String([1, 2, 3])}\n{Store.Feeds.FeedUtils.SignatureBlockEnd}");
        FeedUtils.GetKey(file, openPgpMock.Object).Should().Be(secretKey, because: "the feed would otherwise be saved without a signature");
    }
    [Fact]
    public void AddXsltPolyfill()
    {
        var feed = new Feed {Name = "Test", Summaries = {"Summary"}};

        string result;
        using (var stream = new MemoryStream())
        {
            feed.SaveXml(stream, stylesheet: "feed.xsl");
            FeedUtils.AddXsltPolyfill(stream);
            FeedUtils.AddXsltPolyfill(stream); // Idempotent
            result = stream.ReadToString();
        }

        result.Should().Be(feed.ToXmlString(stylesheet: "feed.xsl")
                               .Replace("<?xml version=\"1.0\"?>", "<?xml version=\"1.0\" encoding=\"utf-8\"?>")
                               .Replace("\n  <name>", $"\n  <script src=\"{FeedUtils.XsltPolyfillUrl}\" xmlns=\"http://www.w3.org/1999/xhtml\" />\n  <name>"));    }
}
