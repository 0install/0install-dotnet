// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using NanoByte.Common.Streams;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Bcpg.Sig;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;

namespace ZeroInstall.Store.Trust;

/// <summary>
/// Runs test methods for <see cref="BouncyCastle"/>.
/// </summary>
public class BouncyCastleTest : OpenPgpTest, IDisposable
{
    private readonly TemporaryDirectory _homeDir = new("0install-unit-test");

    public void Dispose() => _homeDir?.Dispose();

    protected override IOpenPgp OpenPgp => new BouncyCastle(_homeDir);

    protected override void DeployKeyRings()
    {
        typeof(OpenPgpTest).CopyEmbeddedToFile("pubring.gpg", Path.Combine(_homeDir, "pubring.gpg"));
        typeof(OpenPgpTest).CopyEmbeddedToFile("secring.gpg", Path.Combine(_homeDir, "secring.gpg"));
    }

    private static readonly ArraySegment<byte> _data = new([0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);

    [Fact]
    public void GetSecretKeyForSubkey()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);

        openPgp.GetSecretKey(new ErrorSignature(subkeyID)).KeyID.Should().Be(primaryKeyID, because: "subkeys should map back to the primary key");
    }

    [Fact]
    public void SignUsesPrimaryKeyByDefault()
    {
        var (primaryKeyID, _) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);

        var signatureData = openPgp.Sign(_data, openPgp.ListSecretKeys().Single(), "passphrase");

        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(openPgp.ListSecretKeys().Single()))));
        openPgp.Verify(_data, signatureData).Single().KeyID.Should().Be(primaryKeyID);
    }

    [Fact]
    public void ExportKeyIncludesRevocationFromPublicKeyring()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData, revokeSubkeyInPublicKeyring: true);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();

        var signatureData = openPgp.Sign(_data, secretKey, "passphrase");

        using var verifyDir = new TemporaryDirectory("0install-unit-test");
        var verifier = new BouncyCastle(verifyDir);
        verifier.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));
        verifier.Verify(_data, signatureData).Single().KeyID.Should().Be(primaryKeyID);

        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(secretKey, deployDir);
        File.ReadAllText(Path.Combine(deployDir, $"{subkeyID:X16}.gpg")).Should().Be(openPgp.ExportKey(secretKey), because: "clients need to be able to learn about the revocation");
    }

    [Fact]
    public void ExportKeyOmitsTrustPackets()
    {
        DeployKeyRings();
        var openPgp = new BouncyCastle(_homeDir);

        using var stream = PgpUtilities.GetDecoderStream(Encoding.ASCII.GetBytes(openPgp.ExportKey(openPgp.ListSecretKeys().Single())).ToStream());
        var packetStream = new BcpgInputStream(stream);
        var packets = new List<Packet>();
        while (packetStream.ReadPacket() is {} packet) packets.Add(packet);

        packets.OfType<PublicKeyPacket>().Should().HaveCount(2, because: "the primary key and the subkey should be exported");
        packets.Should().NotContain(x => x is TrustPacket, because: "trust packets are only meaningful in the local keyring");
    }

    [Fact]
    public void ExportKeyOmitsLocalSignatures()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), localSigner = GenerateKeyPair(), publicSigner = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, GenerateKeyPair());
        ring = CertifyUserID(ring, localSigner, exportable: false);
        ring = CertifyUserID(ring, publicSigner, exportable: true);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        var exportedKey = ParseRing(openPgp.ExportKey(new ErrorSignature(primaryKey.KeyId))).GetPublicKey();

        exportedKey.GetSignaturesForId(exportedKey.GetUserIds().Single()).Select(x => x.KeyId)
                   .Should().BeEquivalentTo([primaryKey.KeyId, publicSigner.KeyId], because: "local signatures must not be published");
    }

    [Fact]
    public void DeployPublicKeyForSubkeys()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);

        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(openPgp.ListSecretKeys().Single(), deployDir);

        File.Exists(Path.Combine(deployDir, $"{primaryKeyID:X16}.gpg")).Should().BeTrue();
        File.Exists(Path.Combine(deployDir, $"{subkeyID:X16}.gpg")).Should().BeTrue();
    }

    [Fact]
    public void DeployPublicKeyForExpiredSubkeys()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData, subkeyValidSeconds: 30);
        var openPgp = new BouncyCastle(_homeDir);

        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(openPgp.ListSecretKeys().Single(), deployDir);

        File.Exists(Path.Combine(deployDir, $"{primaryKeyID:X16}.gpg")).Should().BeTrue();
        File.Exists(Path.Combine(deployDir, $"{subkeyID:X16}.gpg")).Should().BeTrue("expired subkeys may have signed older feeds");
    }

    [Fact]
    public void DeployPublicKeyRetainsFilesOfRotatedSubkeys()
    {
        var (_, oldSubkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);
        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(openPgp.ListSecretKeys().Single(), deployDir);

        var (_, newSubkeyID) = GenerateKeyRing(KeyFlags.SignData);
        openPgp = new BouncyCastle(_homeDir);
        openPgp.DeployPublicKey(openPgp.ListSecretKeys().Single(), deployDir);

        File.Exists(Path.Combine(deployDir, $"{oldSubkeyID:X16}.gpg")).Should().BeTrue("files of rotated subkeys should be retained");
        File.Exists(Path.Combine(deployDir, $"{newSubkeyID:X16}.gpg")).Should().BeTrue();
    }

    [Fact]
    public void ExportKeyIgnoresForeignRingClaimingKey()
    {
        var primaryKey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, GeneratePublicRing(GenerateKeyPair(), primaryKey, backSignature: false));
        ImportRing(openPgp, ring);

        using var ownerDir = new TemporaryDirectory("0install-unit-test");
        var ownerOnly = new BouncyCastle(ownerDir);
        ImportRing(ownerOnly, ring);

        var keyID = new ErrorSignature(primaryKey.KeyId);
        openPgp.ExportKey(keyID).Should().Be(ownerOnly.ExportKey(keyID));
    }

    private static PgpKeyPair GenerateKeyPair()
    {
        var generator = new RsaKeyPairGenerator();
        generator.Init(new RsaKeyGenerationParameters(BigInteger.ValueOf(0x10001), new SecureRandom(), 1024, 12));
        return new(PublicKeyAlgorithmTag.RsaGeneral, generator.GenerateKeyPair(), DateTime.UtcNow.AddMinutes(-1));
    }

    private static PgpKeyRingGenerator GetRingGenerator(PgpKeyPair primaryKey, PgpKeyPair? signingSubkey = null, bool backSignature = true)
    {
        var primarySubpackets = new PgpSignatureSubpacketGenerator();
        primarySubpackets.SetKeyFlags(false, KeyFlags.CertifyOther | KeyFlags.SignData);

        var generator = new PgpKeyRingGenerator(
            PgpSignature.PositiveCertification, primaryKey, "Test User <test@0install.de>",
            SymmetricKeyAlgorithmTag.Aes256, "passphrase".ToCharArray(), true,
            primarySubpackets.Generate(), null, new SecureRandom());
        if (signingSubkey != null)
        {
            var subpackets = new PgpSignatureSubpacketGenerator();
            subpackets.SetKeyFlags(false, KeyFlags.SignData);
            if (backSignature) generator.AddSubKey(signingSubkey, subpackets.Generate(), null, HashAlgorithmTag.Sha256, HashAlgorithmTag.Sha256);
            else generator.AddSubKey(signingSubkey, subpackets.Generate(), null, HashAlgorithmTag.Sha256);
        }
        return generator;
    }

    /// <summary>
    /// Adds a certification of the primary key's user ID made by another key.
    /// </summary>
    /// <param name="ring">The ring containing the primary key to certify.</param>
    /// <param name="signer">The key to create the certification with.</param>
    /// <param name="exportable"><c>false</c> to create a local signature (like <c>gpg --lsign-key</c>).</param>
    private static PgpPublicKeyRing CertifyUserID(PgpPublicKeyRing ring, PgpKeyPair signer, bool exportable)
    {
        var key = ring.GetPublicKey();
        string userID = key.GetUserIds().Single();

        var subpackets = new PgpSignatureSubpacketGenerator();
        subpackets.SetExportable(true, exportable);
        var generator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(PgpSignature.DefaultCertification, signer.PrivateKey);
        generator.SetHashedSubpackets(subpackets.Generate());
        return PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(key, userID, generator.GenerateCertification(userID, key)));
    }

    private static PgpPublicKeyRing ParseRing(string armoredKey)
        => new(PgpUtilities.GetDecoderStream(Encoding.ASCII.GetBytes(armoredKey).ToStream()));

    private static PgpPublicKeyRing GeneratePublicRing(PgpKeyPair primaryKey, PgpKeyPair? signingSubkey = null, bool backSignature = true)
        => GetRingGenerator(primaryKey, signingSubkey, backSignature).GeneratePublicKeyRing();

    private static void ImportRing(IOpenPgp openPgp, PgpPublicKeyRing ring)
        => openPgp.ImportKey(new(ring.GetEncoded()));

    /// <summary>
    /// Generates a secret key ring with an RSA primary key and one RSA subkey and stores it in <see cref="_homeDir"/>.
    /// </summary>
    /// <param name="subkeyFlags">The key flags for the subkey.</param>
    /// <param name="primaryKeyValidSeconds">The number of seconds after creation (one minute ago) until the primary key expires; 0 for never.</param>
    /// <param name="subkeyValidSeconds">The number of seconds after creation (one minute ago) until the subkey expires; 0 for never.</param>
    /// <param name="revokeSubkeyInPublicKeyring">Store a public keyring containing a revocation of the subkey. Like with GnuPG 1.x, the secret keyring does not contain the revocation.</param>
    private (long primaryKeyID, long subkeyID) GenerateKeyRing(int subkeyFlags, long primaryKeyValidSeconds = 0, long subkeyValidSeconds = 0, bool revokeSubkeyInPublicKeyring = false)
    {
        var random = new SecureRandom();
        var generator = new RsaKeyPairGenerator();
        generator.Init(new RsaKeyGenerationParameters(BigInteger.ValueOf(0x10001), random, 1024, 12));

        var primaryKey = new PgpKeyPair(PublicKeyAlgorithmTag.RsaGeneral, generator.GenerateKeyPair(), DateTime.UtcNow.AddMinutes(-1));
        var subkey = new PgpKeyPair(PublicKeyAlgorithmTag.RsaGeneral, generator.GenerateKeyPair(), DateTime.UtcNow.AddMinutes(-1));

        var primaryFlags = new PgpSignatureSubpacketGenerator();
        primaryFlags.SetKeyFlags(false, KeyFlags.CertifyOther | KeyFlags.SignData);
        if (primaryKeyValidSeconds != 0)
            primaryFlags.SetKeyExpirationTime(false, primaryKeyValidSeconds);
        var subFlags = new PgpSignatureSubpacketGenerator();
        subFlags.SetKeyFlags(false, subkeyFlags);
        if (subkeyValidSeconds != 0)
            subFlags.SetKeyExpirationTime(false, subkeyValidSeconds);

        var ringGenerator = new PgpKeyRingGenerator(
            PgpSignature.PositiveCertification, primaryKey, "Test User <test@0install.de>",
            SymmetricKeyAlgorithmTag.Aes256, "passphrase".ToCharArray(), true,
            primaryFlags.Generate(), null, random);
        ringGenerator.AddSubKey(subkey, subFlags.Generate(), null);

        using (var stream = File.Create(Path.Combine(_homeDir, "secring.gpg")))
            ringGenerator.GenerateSecretKeyRing().Encode(stream);

        if (revokeSubkeyInPublicKeyring)
        {
            var publicRing = ringGenerator.GeneratePublicKeyRing();
            var publicSubkey = publicRing.GetPublicKey(subkey.KeyId);
            var revocationGenerator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
            revocationGenerator.InitSign(PgpSignature.SubkeyRevocation, primaryKey.PrivateKey);
            var revocation = revocationGenerator.GenerateCertification(primaryKey.PublicKey, publicSubkey);
            publicRing = PgpPublicKeyRing.InsertPublicKey(publicRing, PgpPublicKey.AddCertification(publicSubkey, revocation));
            using var stream = File.Create(Path.Combine(_homeDir, "pubring.gpg"));
            publicRing.Encode(stream);
        }

        return (primaryKey.KeyId, subkey.KeyId);
    }
}
