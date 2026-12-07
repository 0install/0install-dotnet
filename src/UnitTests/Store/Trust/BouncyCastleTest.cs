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
    public void SignUsesSigningSubkey()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        secretKey.KeyID.Should().Be(primaryKeyID);

        var signatureData = openPgp.Sign(_data, secretKey, "passphrase");

        using var verifyDir = new TemporaryDirectory("0install-unit-test");
        var verifier = new BouncyCastle(verifyDir);
        verifier.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));
        var signature = (ValidSignature)verifier.Verify(_data, signatureData).Single();
        signature.KeyID.Should().Be(primaryKeyID, because: "subkey signatures should be attributed to the primary key");
        signature.Fingerprint.Should().Be(secretKey.Fingerprint);
        signature.SubkeyFingerprint.Should().NotBeNull();
        OpenPgpUtils.FingerprintToKeyID(signature.SubkeyFingerprint!).Should().Be(subkeyID);

        openPgp.GetSecretKey(signature).Should().Be(secretKey);
    }

    [Fact]
    public void SignUsesPrimaryKeyWithoutSigningSubkey()
    {
        var (primaryKeyID, _) = GenerateKeyRing(KeyFlags.EncryptComms | KeyFlags.EncryptStorage);
        var openPgp = new BouncyCastle(_homeDir);

        var signatureData = openPgp.Sign(_data, openPgp.ListSecretKeys().Single(), "passphrase");

        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(openPgp.ListSecretKeys().Single()))));
        var signature = (ValidSignature)openPgp.Verify(_data, signatureData).Single();
        signature.KeyID.Should().Be(primaryKeyID);
        signature.SubkeyFingerprint.Should().BeNull();
    }

    [Fact]
    public void SigningSubkeyWithoutBackSignatureIsRejected()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData, backSignature: false);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        var defaultSignature = openPgp.Sign(_data, secretKey, "passphrase");
        openPgp.Verify(_data, defaultSignature).Single().KeyID.Should().Be(primaryKeyID, because: "subkeys without back signatures should not be selected for signing");

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey with {KeyID = subkeyID}, "passphrase"));
        openPgp.Verify(_data, SignDirectly(subkeyID)).Single().Should().Be(new ErrorSignature(subkeyID));
    }

    [Fact]
    public void SignRejectsExplicitSubkeyNotUsableForSigning()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.EncryptComms | KeyFlags.EncryptStorage);
        var openPgp = new BouncyCastle(_homeDir);

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkeyID}, "passphrase"));
    }

    [Fact]
    public void SubkeySignatureOfExpiredPrimaryKeyIsRejected()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, primaryKeyValidSeconds: 30);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey, "passphrase"));
        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey with {KeyID = subkeyID}, "passphrase"));
        openPgp.Verify(_data, SignDirectly(subkeyID)).Single().Should().Be(new ErrorSignature(subkeyID));
    }

    [Fact]
    public void PrimaryKeySignatureIsOnlyValidBeforeExpiry()
    {
        var (primaryKeyID, _) = GenerateKeyRing(KeyFlags.EncryptComms | KeyFlags.EncryptStorage, primaryKeyValidSeconds: 30);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey, "passphrase"));
        openPgp.Verify(_data, SignDirectly(primaryKeyID)).Single().Should().Be(new ErrorSignature(primaryKeyID));
        openPgp.Verify(_data, SignDirectly(primaryKeyID, DateTime.UtcNow.AddSeconds(-45))).Single().Should().BeOfType<ValidSignature>(because: "signatures made before expiry remain valid");
    }

    [Fact]
    public void SignSkipsSubkeyRevokedInPublicKeyring()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData, revokeSubkeyInPublicKeyring: true);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey with {KeyID = subkeyID}, "passphrase"));
        var signatureData = openPgp.Sign(_data, secretKey, "passphrase");

        using var verifyDir = new TemporaryDirectory("0install-unit-test");
        var verifier = new BouncyCastle(verifyDir);
        verifier.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));
        var signature = (ValidSignature)verifier.Verify(_data, signatureData).Single();
        signature.KeyID.Should().Be(primaryKeyID);
        signature.SubkeyFingerprint.Should().BeNull(because: "revoked subkeys should not be used for signing");
        verifier.Verify(_data, SignDirectly(subkeyID)).Single().Should().Be(new ErrorSignature(subkeyID), because: "the exported key should include the revocation");

        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(secretKey, deployDir);
        File.Exists(Path.Combine(deployDir, $"{subkeyID:X16}.gpg")).Should().BeFalse();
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

    /// <summary>
    /// Generates a secret key ring with an RSA primary key and one RSA subkey and stores it in <see cref="_homeDir"/>.
    /// </summary>
    /// <param name="subkeyFlags">The key flags for the subkey.</param>
    /// <param name="backSignature">Add a primary key binding signature (back signature) made by the subkey.</param>
    /// <param name="primaryKeyValidSeconds">The number of seconds after creation (one minute ago) until the primary key expires; 0 for never.</param>
    /// <param name="subkeyValidSeconds">The number of seconds after creation (one minute ago) until the subkey expires; 0 for never.</param>
    /// <param name="revokeSubkeyInPublicKeyring">Store a public keyring containing a revocation of the subkey. Like with GnuPG 1.x, the secret keyring does not contain the revocation.</param>
    private (long primaryKeyID, long subkeyID) GenerateKeyRing(int subkeyFlags, bool backSignature = true, long primaryKeyValidSeconds = 0, long subkeyValidSeconds = 0, bool revokeSubkeyInPublicKeyring = false)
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
        if (backSignature)
            ringGenerator.AddSubKey(subkey, subFlags.Generate(), null, HashAlgorithmTag.Sha256, HashAlgorithmTag.Sha256);
        else
            ringGenerator.AddSubKey(subkey, subFlags.Generate(), null, HashAlgorithmTag.Sha256);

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

    /// <summary>
    /// Signs <see cref="_data"/> with a specific key from the secret keyring in <see cref="_homeDir"/>, bypassing the key selection and validation of <see cref="BouncyCastle.Sign"/>.
    /// </summary>
    /// <param name="keyID">The ID of the primary key or subkey to sign with.</param>
    /// <param name="time">The creation time to put into the signature; <c>null</c> for now.</param>
    private byte[] SignDirectly(long keyID, DateTime? time = null)
    {
        PgpSecretKeyRingBundle bundle;
        using (var stream = File.OpenRead(Path.Combine(_homeDir, "secring.gpg")))
            bundle = new(stream);
        var secretKey = bundle.GetSecretKey(keyID);

        var generator = new PgpSignatureGenerator(secretKey.PublicKey.Algorithm, HashAlgorithmTag.Sha256);
        generator.InitSign(PgpSignature.BinaryDocument, secretKey.ExtractPrivateKey("passphrase".ToCharArray()));
        if (time != null)
        {
            var subpackets = new PgpSignatureSubpacketGenerator();
            subpackets.SetSignatureCreationTime(false, time.Value);
            generator.SetHashedSubpackets(subpackets.Generate());
        }
        generator.Update(_data.Array!, _data.Offset, _data.Count);
        return generator.Generate().GetEncoded();
    }
}
