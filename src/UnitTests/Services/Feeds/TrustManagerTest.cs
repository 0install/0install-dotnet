// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Net.Sockets;
using System.Text;
using NanoByte.Common.Net;
using NanoByte.Common.Streams;
using ZeroInstall.Model.Trust;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Feeds;
using ZeroInstall.Store.Trust;

namespace ZeroInstall.Services.Feeds;

/// <summary>
/// Contains test methods for <see cref="TrustManager"/>.
/// </summary>
public class TrustManagerTest : TestWithMocks
{
    #region Constants
    private const string FeedText = "Feed data\n";
    private readonly ArraySegment<byte> _feedBytes = new(Encoding.UTF8.GetBytes(FeedText));
    private static readonly byte[] _signatureBytes = Encoding.UTF8.GetBytes("Signature data");
    private static readonly string _signatureBase64 = Convert.ToBase64String(_signatureBytes).Insert(10, "\n");
    private static readonly byte[] _combinedBytes = Encoding.UTF8.GetBytes(FeedText + FeedUtils.SignatureBlockStart + _signatureBase64 + FeedUtils.SignatureBlockEnd);

    private const string KeyInfoResponse = @"<?xml version='1.0'?><key-lookup><item vote=""good"">Key information</item></key-lookup>";

    private static readonly byte[] _keyBytes = EncodingUtils.Utf8.GetBytes("key");
    private static Stream KeyStream => _keyBytes.ToStream();
    #endregion

    private readonly Config _config = new()
    {
        KeyInfoServer = null,
        AutoApproveKeys = false
    };

    private readonly TemporaryFile _tempFile = new("0install-test-feed");
    private readonly TrustDB _trustDB;
    private readonly MockTaskHandler _handler = new();
    private readonly Mock<IOpenPgp> _openPgpMock;
    private readonly Mock<IFeedCache> _feedCacheMock;
    private readonly ITrustManager _trustManager;

    public TrustManagerTest()
    {
        _trustDB = new() {FilePath = _tempFile};
        _feedCacheMock = GetMock<IFeedCache>();
        _openPgpMock = GetMock<IOpenPgp>();
        _trustManager = new TrustManager(_trustDB, _config, _openPgpMock.Object, _feedCacheMock.Object, _handler);
    }

    public override void Dispose()
    {
        _tempFile.Dispose();
        base.Dispose();
    }

    [Fact]
    public void PreviouslyTrusted()
    {
        RegisterKey();
        TrustKey();

        _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                     .Should().Be(OpenPgpUtilsTest.TestSignature);
    }

    [Fact]
    public void PreviouslyTrustedSubkey()
    {
        var subkeyFingerprint = OpenPgpUtils.ParseFingerprint("0123456789ABCDEF0123456789ABCDEF01234567");
        var signature = OpenPgpUtilsTest.TestSignature with {SubkeyFingerprint = subkeyFingerprint};
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([signature]);
        _trustDB.TrustKey("0123456789ABCDEF0123456789ABCDEF01234567", new Domain("localhost"));

        _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                     .Should().Be(signature, because: "trust recorded for the subkey fingerprint by older versions should still be honored");
    }

    [Fact]
    public void BadSignature()
    {
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([new BadSignature(KeyID: 123)]);

        Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml")));
        IsKeyTrusted().Should().BeFalse(because: "Key should not be trusted");
    }

    [Fact]
    public void MultipleSignatures()
    {
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([new BadSignature(KeyID: 123), OpenPgpUtilsTest.TestSignature]);
        TrustKey();

        _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                     .Should().Be(OpenPgpUtilsTest.TestSignature);
    }

    [Fact]
    public void ExistingKeyAndReject()
    {
        RegisterKey();
        _handler.AnswerQuestionWith = false;

        Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml")));
        IsKeyTrusted().Should().BeFalse(because: "Key should not be trusted");
    }

    [Fact]
    public void ExistingKeyAndApprove()
    {
        RegisterKey();
        _handler.AnswerQuestionWith = true;

        _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                     .Should().Be(OpenPgpUtilsTest.TestSignature);
        IsKeyTrusted().Should().BeTrue(because: "Key should be trusted");
    }

    [Fact]
    public void ExistingKeyAndNoAutoTrust()
    {
        RegisterKey();
        _feedCacheMock.Setup(x => x.Contains(new("http://localhost/test.xml"))).Returns(true);
        _handler.AnswerQuestionWith = false;

        using (var keyInfoServer = new MicroServer($"key/{OpenPgpUtilsTest.TestSignature.FormatFingerprint()}", KeyInfoResponse.ToStream()))
        {
            UseKeyInfoServer(keyInfoServer.ServerUri);
            Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml")));
        }
        IsKeyTrusted().Should().BeFalse(because: "Key should not be trusted");
    }

    [Fact]
    public void ExistingKeyAndAutoTrust()
    {
        RegisterKey();
        _feedCacheMock.Setup(x => x.Contains(new("http://localhost/test.xml"))).Returns(false);

        using (var keyInfoServer = new MicroServer($"key/{OpenPgpUtilsTest.TestSignature.FormatFingerprint()}", KeyInfoResponse.ToStream()))
        {
            UseKeyInfoServer(keyInfoServer.ServerUri);
            _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
        }
        IsKeyTrusted().Should().BeTrue(because: "Key should be trusted");
    }

    [Fact]
    public void KeyInfoServerError()
    {
        RegisterKey();
        _handler.AnswerQuestionWith = true;

        using (var keyInfoServer = new MicroServer("unrelated", KeyInfoResponse.ToStream())) // Responds with 404
        {
            UseKeyInfoServer(keyInfoServer.ServerUri);
            _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
        }
        _handler.LastQuestion.Should().Contain(Properties.Resources.NoKeyInfoServerData);
    }

    [Fact]
    public void KeyInfoServerConnectionLost()
    {
        RegisterKey();
        _handler.AnswerQuestionWith = true;

        var listener = new TcpListener(IPAddress.Loopback, port: 0);
        listener.Start();
        try
        {
            var response = Task.Run(() =>
            {
                using var client = listener.AcceptTcpClient();
                using var stream = client.GetStream();
                _ = stream.Read(new byte[4096], 0, 4096);
                byte[] truncated = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\n<?xml version='1.0'?><key-lookup>");
                stream.Write(truncated, 0, truncated.Length);
            }, TestContext.Current.CancellationToken);

            UseKeyInfoServer(new($"http://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/"));
            _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"))
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
            response.IsCompleted.Should().BeTrue();
        }
        finally
        {
            listener.Stop();
        }
        _handler.LastQuestion.Should().Contain(Properties.Resources.NoKeyInfoServerData);
    }

    [Fact]
    public void DownloadKeyAndReject()
    {
        ExpectKeyImport();
        _handler.AnswerQuestionWith = false;

        using (var server = new MicroServer($"{OpenPgpUtilsTest.TestKeyIDString}.gpg", KeyStream))
            Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new FeedUri($"{server.ServerUri}test.xml")));
        IsKeyTrusted().Should().BeFalse(because: "Key should not be trusted");
    }

    [Fact]
    public void DownloadKeyAndApprove()
    {
        ExpectKeyImport();
        _handler.AnswerQuestionWith = true;

        using (var server = new MicroServer($"{OpenPgpUtilsTest.TestKeyIDString}.gpg", KeyStream))
        {
            _trustManager.CheckTrust(_combinedBytes, new FeedUri($"{server.ServerUri}test.xml"))
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
        }
        IsKeyTrusted().Should().BeTrue(because: "Key should be trusted");
    }

    [Fact]
    public void DownloadKeyFromMirrorAndApprove()
    {
        ExpectKeyImport();
        _handler.AnswerQuestionWith = true;

        const string exampleDomain = "example"; // Can't use "localhost" because mirror is not used for loopback URIs
        using (var server = new MicroServer($"keys/{OpenPgpUtilsTest.TestKeyIDString}.gpg", KeyStream))
        {
            _config.FeedMirror = new(server.ServerUri);
            _trustManager.CheckTrust(_combinedBytes, new($"http://{exampleDomain}:9999/test/feed.xml"))
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
        }
        IsKeyTrusted(exampleDomain).Should().BeTrue(because: "Key should be trusted");
    }

    [Fact]
    public void LoadKeyFromCallbackAndApprove()
    {
        ExpectKeyImport();
        _handler.AnswerQuestionWith = true;

        using (var tempDir = new TemporaryDirectory("0install-test-trust"))
        {
            var feedUri = new FeedUri("http://localhost/test.xml");
            string keyPath = Path.Combine(tempDir, $"{OpenPgpUtilsTest.TestKeyIDString}.gpg");
            KeyStream.CopyToFile(keyPath);

            _trustManager.CheckTrust(_combinedBytes, feedUri,
                              keyCallback: id => id == OpenPgpUtilsTest.TestKeyIDString ? new(_keyBytes) : null)
                         .Should().Be(OpenPgpUtilsTest.TestSignature);
        }
        IsKeyTrusted().Should().BeTrue(because: "Key should be trusted");
    }

    [Fact]
    public void RefreshKeyOnErrorSignature()
    {
        _openPgpMock.SetupSequence(x => x.Verify(_feedBytes, _signatureBytes))
                    .Returns([new ErrorSignature(OpenPgpUtilsTest.TestKeyID)])
                    .Returns([OpenPgpUtilsTest.TestSignature]);
        _openPgpMock.Setup(x => x.ImportKey(It.Is<ArraySegment<byte>>(segment => segment.SequenceEqual(_keyBytes))));
        TrustKey();

        using var server = new MicroServer($"{OpenPgpUtilsTest.TestKeyIDString}.gpg", KeyStream);
        _trustManager.CheckTrust(_combinedBytes, new FeedUri($"{server.ServerUri}test.xml"))
                     .Should().Be(OpenPgpUtilsTest.TestSignature, because: "the local copy of the key may be outdated");
    }

    [Fact]
    public void RefreshKeyOnErrorSignatureUnsuccessful()
    {
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([new ErrorSignature(OpenPgpUtilsTest.TestKeyID)]);
        _openPgpMock.Setup(x => x.ImportKey(It.IsAny<ArraySegment<byte>>()));
        TrustKey();

        Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"), keyCallback: _ => new(_keyBytes)));
        _openPgpMock.Verify(x => x.ImportKey(It.IsAny<ArraySegment<byte>>()), Times.Once);
    }

    [Fact]
    public void RefreshKeyOnErrorSignatureOffline()
    {
        _config.NetworkUse = NetworkLevel.Offline;
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([new ErrorSignature(OpenPgpUtilsTest.TestKeyID)]);

        Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml")));
    }

    [Fact]
    public void NoKeyRefreshOnBadSignature()
    {
        _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([new BadSignature(OpenPgpUtilsTest.TestKeyID)]);
        TrustKey();

        bool keyRequested = false;
        Assert.Throws<SignatureException>(() => _trustManager.CheckTrust(_combinedBytes, new("http://localhost/test.xml"), keyCallback: _ =>
        {
            keyRequested = true;
            return null;
        }));
        keyRequested.Should().BeFalse(because: "an updated key cannot fix data that was tampered with");
    }

    private void RegisterKey()
        => _openPgpMock.Setup(x => x.Verify(_feedBytes, _signatureBytes)).Returns([OpenPgpUtilsTest.TestSignature]);

    private void TrustKey()
        => _trustDB.TrustKey(OpenPgpUtilsTest.TestSignature.FormatFingerprint(), new Domain("localhost"));

    private bool IsKeyTrusted(string domain = "localhost")
        => _trustDB.IsTrusted(OpenPgpUtilsTest.TestSignature.FormatFingerprint(), new Domain {Value = domain});

    private void ExpectKeyImport()
    {
        _openPgpMock.SetupSequence(x => x.Verify(_feedBytes, _signatureBytes))
                    .Returns([new MissingKeySignature(OpenPgpUtilsTest.TestKeyID)])
                    .Returns([OpenPgpUtilsTest.TestSignature]);
        _openPgpMock.Setup(x => x.ImportKey(It.Is<ArraySegment<byte>>(segment => segment.SequenceEqual(_keyBytes))));
    }

    private void UseKeyInfoServer(Uri uri)
    {
        _config.AutoApproveKeys = true;
        _config.KeyInfoServer = new FeedUri(uri);
    }
}
