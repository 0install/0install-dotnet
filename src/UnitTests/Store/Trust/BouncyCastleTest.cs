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
    public void SubkeySignatureIsAttributedToPrimaryKey()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        var signature = (ValidSignature)openPgp.Verify(_data, SignDirectly(subkeyID)).Single();
        signature.KeyID.Should().Be(primaryKeyID);
        signature.Fingerprint.Should().Be(secretKey.Fingerprint);
        signature.SubkeyFingerprint.Should().NotBeNull();
        OpenPgpUtils.FingerprintToKeyID(signature.SubkeyFingerprint!).Should().Be(subkeyID);
    }

    [Fact]
    public void SignUsesExplicitSubkey()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        secretKey.KeyID.Should().Be(primaryKeyID);

        var signatureData = openPgp.Sign(_data, secretKey with {KeyID = subkeyID}, "passphrase");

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
    public void SignUsesPrimaryKeyByDefault()
    {
        var (primaryKeyID, _) = GenerateKeyRing(KeyFlags.SignData);
        var openPgp = new BouncyCastle(_homeDir);

        var signatureData = openPgp.Sign(_data, openPgp.ListSecretKeys().Single(), "passphrase");

        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(openPgp.ListSecretKeys().Single()))));
        var signature = (ValidSignature)openPgp.Verify(_data, signatureData).Single();
        signature.KeyID.Should().Be(primaryKeyID);
        signature.SubkeyFingerprint.Should().BeNull();
    }

    [Fact]
    public void SignRejectsExplicitSubkeyNotUsableForSigning()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.EncryptComms | KeyFlags.EncryptStorage);
        var openPgp = new BouncyCastle(_homeDir);

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkeyID}, "passphrase"));
    }

    [Fact]
    public void SignRejectsExplicitSubkeyWithoutBackSignature()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, backSignature: false);
        var openPgp = new BouncyCastle(_homeDir);

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkeyID}, "passphrase"));
    }

    [Fact]
    public void SignRejectsExplicitSubkeyOfExpiredPrimaryKey()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, primaryKeyValidSeconds: 30);
        var openPgp = new BouncyCastle(_homeDir);

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkeyID}, "passphrase"));
    }

    [Fact]
    public void SignRejectsExplicitSubkeyRevokedInPublicKeyring()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, revokeSubkeyInPublicKeyring: true);
        var openPgp = new BouncyCastle(_homeDir);

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkeyID}, "passphrase"));
    }

    [Fact]
    public void SignRejectsExplicitSubkeyMissingFromPublicKeyringWithRevokedPrimaryKey()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        using (var stream = File.Create(Path.Combine(_homeDir, "secring.gpg")))
            GetRingGenerator(primaryKey, subkey).GenerateSecretKeyRing().Encode(stream);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, RevokePrimaryKey(GeneratePublicRing(primaryKey), revokeWith: primaryKey));

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, openPgp.ListSecretKeys().Single() with {KeyID = subkey.KeyId}, "passphrase"));
    }

    [Fact]
    public void SigningSubkeyWithoutBackSignatureIsRejected()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, backSignature: false);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        openPgp.Verify(_data, SignDirectly(subkeyID)).Single().Should().Be(new ErrorSignature(subkeyID));
    }

    [Fact]
    public void SubkeySignatureOfExpiredPrimaryKeyIsRejected()
    {
        var (_, subkeyID) = GenerateKeyRing(KeyFlags.SignData, primaryKeyValidSeconds: 30);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();
        openPgp.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey, "passphrase"));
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
    public void ExportKeyIncludesRevocationFromPublicKeyring()
    {
        var (primaryKeyID, subkeyID) = GenerateKeyRing(KeyFlags.SignData, revokeSubkeyInPublicKeyring: true);
        var openPgp = new BouncyCastle(_homeDir);
        var secretKey = openPgp.ListSecretKeys().Single();

        var signatureData = openPgp.Sign(_data, secretKey, "passphrase");

        using var verifyDir = new TemporaryDirectory("0install-unit-test");
        var verifier = new BouncyCastle(verifyDir);
        verifier.ImportKey(new ArraySegment<byte>(Encoding.ASCII.GetBytes(openPgp.ExportKey(secretKey))));
        var signature = (ValidSignature)verifier.Verify(_data, signatureData).Single();
        signature.KeyID.Should().Be(primaryKeyID);
        signature.SubkeyFingerprint.Should().BeNull();
        verifier.Verify(_data, SignDirectly(subkeyID)).Single().Should().Be(new ErrorSignature(subkeyID), because: "the exported key should include the revocation");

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
    public void ImportKeyAddsNewSubkeysToKnownKey()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, GeneratePublicRing(primaryKey));
        ImportRing(openPgp, GeneratePublicRing(primaryKey, subkey));

        var signature = SignWith(subkey);
        openPgp.Verify(_data, signature).Single().Should().BeOfType<ValidSignature>()
               .Which.KeyID.Should().Be(primaryKey.KeyId);
        new BouncyCastle(_homeDir).Verify(_data, signature).Single().Should().BeOfType<ValidSignature>(because: "merged key should be persisted");

        ImportRing(openPgp, GeneratePublicRing(primaryKey));
        openPgp.Verify(_data, signature).Single().Should().BeOfType<ValidSignature>(because: "importing an outdated copy should not remove subkeys");
    }

    [Fact]
    public void ImportKeyAppliesExtendedExpiryToKnownKey()
    {
        var primaryKey = GenerateKeyPair();
        var signature = SignWith(primaryKey);
        var openPgp = new BouncyCastle(_homeDir);

        ImportRing(openPgp, GeneratePublicRing(primaryKey, validSeconds: 30, selfSignatureTime: DateTime.UtcNow.AddSeconds(-50)));
        openPgp.Verify(_data, signature).Single().Should().Be(new ErrorSignature(primaryKey.KeyId));

        ImportRing(openPgp, GeneratePublicRing(primaryKey, validSeconds: 3600));
        openPgp.Verify(_data, signature).Single().Should().BeOfType<ValidSignature>();
    }

    [Fact]
    public void ImportKeyAppliesRevocationToKnownKey()
    {
        var primaryKey = GenerateKeyPair();
        var signature = SignWith(primaryKey);
        var openPgp = new BouncyCastle(_homeDir);

        var ring = GeneratePublicRing(primaryKey);
        ImportRing(openPgp, ring);
        openPgp.Verify(_data, signature).Single().Should().BeOfType<ValidSignature>();

        ImportRing(openPgp, RevokePrimaryKey(ring, revokeWith: primaryKey));
        openPgp.Verify(_data, signature).Single().Should().Be(new ErrorSignature(primaryKey.KeyId));
    }

    [Theory, InlineData(PgpSignature.SubkeyBinding), InlineData(PgpSignature.DefaultCertification), InlineData(PgpSignature.DirectKey)]
    public void ImportKeyMergesKeyWithVersion3Signature(int signatureType)
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var publicKey = ring.GetPublicKey();
        var version3Signature = GenerateVersion3Signature(signatureType, primaryKey, publicKey);
        ring = PgpPublicKeyRing.InsertPublicKey(ring, signatureType switch
        {
            PgpSignature.SubkeyBinding => PgpPublicKey.AddCertification(ring.GetPublicKey(subkey.KeyId), version3Signature),
            PgpSignature.DefaultCertification => PgpPublicKey.AddCertification(publicKey, publicKey.GetUserIds().Single(), version3Signature),
            _ => PgpPublicKey.AddCertification(publicKey, version3Signature)
        });

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);
        ImportRing(openPgp, ring);
        openPgp.Verify(_data, SignWith(subkey)).Single().Should().BeOfType<ValidSignature>();

        ImportRing(openPgp, RevokePrimaryKey(ring, revokeWith: primaryKey));
        openPgp.Verify(_data, SignWith(subkey)).Single().Should().Be(new ErrorSignature(subkey.KeyId), because: "the revocation should be merged");
        ParseRing(openPgp.ExportKey(new ErrorSignature(primaryKey.KeyId))).GetPublicKeys()
            .SelectMany(x => x.GetSignatures()).Count(x => x.Version == 3)
            .Should().Be(1, because: "existing signatures should be neither lost nor duplicated");
    }

    [Fact]
    public void ImportKeyAddsNewVersion3SignatureToKnownKey()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        ImportRing(openPgp, PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(
            ring.GetPublicKey(), GenerateVersion3Signature(PgpSignature.KeyRevocation, primaryKey, primaryKey.PublicKey))));

        openPgp.Verify(_data, SignWith(subkey)).Single().Should().Be(new ErrorSignature(subkey.KeyId), because: "version 3 revocations should be merged");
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

    [Theory, InlineData(false), InlineData(true)]
    public void ForeignRingClaimingKeyDoesNotAffectOwner(bool claimPrimaryKey)
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var claimedKey = claimPrimaryKey ? primaryKey : subkey;
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, GeneratePublicRing(GenerateKeyPair(), claimedKey, backSignature: false));
        openPgp.Verify(_data, SignWith(claimedKey)).Single().Should().Be(new ErrorSignature(claimedKey.KeyId));

        ImportRing(openPgp, GeneratePublicRing(primaryKey, subkey));
        openPgp.Verify(_data, SignWith(claimedKey)).Single().Should().BeOfType<ValidSignature>()
               .Which.KeyID.Should().Be(primaryKey.KeyId);
    }

    [Fact]
    public void ForgedPrimaryKeyRevocationIsIgnored()
    {
        var primaryKey = GenerateKeyPair();
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, RevokePrimaryKey(GeneratePublicRing(primaryKey), revokeWith: GenerateKeyPair()));

        openPgp.Verify(_data, SignWith(primaryKey)).Single().Should().BeOfType<ValidSignature>();
    }

    [Fact]
    public void ForgedPrimaryKeyRevocationDoesNotAffectSubkeys()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var generator = GetForgingGenerator(PgpSignature.KeyRevocation, claimedKeyID: primaryKey.KeyId);
        ring = PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(
            ring.GetPublicKey(), generator.GenerateCertification(primaryKey.PublicKey)));

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        openPgp.Verify(_data, SignWith(subkey)).Single().Should().BeOfType<ValidSignature>();
    }

    [Theory, InlineData(PgpSignature.SubkeyRevocation), InlineData(PgpSignature.SubkeyBinding)]
    public void ForgedSubkeySignatureIsIgnored(int signatureType)
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var generator = GetForgingGenerator(signatureType, claimedKeyID: primaryKey.KeyId);
        ring = PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(
            ring.GetPublicKey(subkey.KeyId), generator.GenerateCertification(primaryKey.PublicKey, subkey.PublicKey)));

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        openPgp.Verify(_data, SignWith(subkey)).Single().Should().BeOfType<ValidSignature>();
    }

    [Fact]
    public void ForgedPrimaryKeyExpiryIsIgnored()
    {
        var primaryKey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey);
        var generator = GetForgingGenerator(PgpSignature.DirectKey, claimedKeyID: primaryKey.KeyId, validSeconds: 1);
        ring = PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(
            ring.GetPublicKey(), generator.GenerateCertification(primaryKey.PublicKey)));

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        openPgp.Verify(_data, SignWith(primaryKey)).Single().Should().BeOfType<ValidSignature>();
    }

    [Fact]
    public void ExpiryInDirectKeySignatureIsHonored()
    {
        var primaryKey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey);
        var subpackets = new PgpSignatureSubpacketGenerator();
        subpackets.SetKeyExpirationTime(false, 30);
        var generator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(PgpSignature.DirectKey, primaryKey.PrivateKey);
        generator.SetHashedSubpackets(subpackets.Generate());
        ring = PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(
            ring.GetPublicKey(), generator.GenerateCertification(primaryKey.PublicKey)));

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        openPgp.Verify(_data, SignWith(primaryKey)).Single().Should().Be(new ErrorSignature(primaryKey.KeyId));
    }

    [Fact]
    public void SubkeyWithVersion3BindingIsRejected()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var publicSubkey = ring.GetPublicKey(subkey.KeyId);
        publicSubkey = PgpPublicKey.RemoveCertification(publicSubkey, publicSubkey.GetSignaturesOfType(PgpSignature.SubkeyBinding).Single());

        var binding = GenerateVersion3Signature(PgpSignature.SubkeyBinding, primaryKey, primaryKey.PublicKey, publicSubkey);
        binding.InitVerify(primaryKey.PublicKey);
        binding.VerifyCertification(primaryKey.PublicKey, publicSubkey).Should().BeTrue(because: "otherwise this would not test what happens after verification");
        ring = PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(publicSubkey, binding));

        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);

        openPgp.Verify(_data, SignWith(subkey)).Single().Should().Be(new ErrorSignature(subkey.KeyId));

        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(new ErrorSignature(primaryKey.KeyId), deployDir);
        File.Exists(Path.Combine(deployDir, $"{primaryKey.KeyId:X16}.gpg")).Should().BeTrue();
    }

    [Fact]
    public void SignRejectsPrimaryKeyRevokedInPublicKeyring()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        using (var stream = File.Create(Path.Combine(_homeDir, "secring.gpg")))
            GetRingGenerator(primaryKey, subkey).GenerateSecretKeyRing().Encode(stream);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, RevokePrimaryKey(GeneratePublicRing(primaryKey), revokeWith: primaryKey));
        var secretKey = openPgp.ListSecretKeys().Single();

        Assert.Throws<KeyNotFoundException>(() => openPgp.Sign(_data, secretKey, "passphrase"));
    }

    [Fact]
    public void DeployPublicKeyUpdatesFilesOfRevokedSubkeys()
    {
        PgpKeyPair primaryKey = GenerateKeyPair(), subkey = GenerateKeyPair();
        var ring = GeneratePublicRing(primaryKey, subkey);
        var openPgp = new BouncyCastle(_homeDir);
        ImportRing(openPgp, ring);
        using var deployDir = new TemporaryDirectory("0install-unit-test");
        openPgp.DeployPublicKey(new ErrorSignature(primaryKey.KeyId), deployDir);

        ImportRing(openPgp, RevokePrimaryKey(ring, revokeWith: primaryKey));
        openPgp.DeployPublicKey(new ErrorSignature(primaryKey.KeyId), deployDir);

        using var verifyDir = new TemporaryDirectory("0install-unit-test");
        var verifier = new BouncyCastle(verifyDir);
        verifier.ImportKey(new(File.ReadAllBytes(Path.Combine(deployDir, $"{subkey.KeyId:X16}.gpg"))));
        verifier.Verify(_data, SignWith(subkey)).Single().Should().Be(new ErrorSignature(subkey.KeyId), because: "clients download the file named after the subkey and need to learn about the revocation");
    }

    private static PgpKeyPair GenerateKeyPair()
    {
        var generator = new RsaKeyPairGenerator();
        generator.Init(new RsaKeyGenerationParameters(BigInteger.ValueOf(0x10001), new SecureRandom(), 1024, 12));
        return new(PublicKeyAlgorithmTag.RsaGeneral, generator.GenerateKeyPair(), DateTime.UtcNow.AddMinutes(-1));
    }

    private static PgpKeyRingGenerator GetRingGenerator(PgpKeyPair primaryKey, PgpKeyPair? signingSubkey = null, bool backSignature = true, long validSeconds = 0, DateTime? selfSignatureTime = null)
    {
        var primarySubpackets = new PgpSignatureSubpacketGenerator();
        primarySubpackets.SetKeyFlags(false, KeyFlags.CertifyOther | KeyFlags.SignData);
        if (validSeconds != 0) primarySubpackets.SetKeyExpirationTime(false, validSeconds);
        if (selfSignatureTime != null) primarySubpackets.SetSignatureCreationTime(false, selfSignatureTime.Value);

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

    private static PgpPublicKeyRing GeneratePublicRing(PgpKeyPair primaryKey, PgpKeyPair? signingSubkey = null, bool backSignature = true, long validSeconds = 0, DateTime? selfSignatureTime = null)
        => GetRingGenerator(primaryKey, signingSubkey, backSignature, validSeconds, selfSignatureTime).GeneratePublicKeyRing();

    /// <summary>
    /// Creates a version 3 signature over one or more keys.
    /// </summary>
    private static PgpSignature GenerateVersion3Signature(int signatureType, PgpKeyPair signer, params PgpPublicKey[] signedKeys)
    {
        var generator = new PgpV3SignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(signatureType, signer.PrivateKey);
        foreach (var key in signedKeys)
        {
            byte[] body = key.PublicKeyPacket.GetEncodedContents();
            generator.Update(0x99, (byte)(body.Length >> 8), (byte)body.Length);
            generator.Update(body);
        }
        return generator.Generate();
    }

    private static PgpPublicKeyRing RevokePrimaryKey(PgpPublicKeyRing ring, PgpKeyPair revokeWith)
    {
        var generator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(PgpSignature.KeyRevocation, revokeWith.PrivateKey);
        return PgpPublicKeyRing.InsertPublicKey(ring, PgpPublicKey.AddCertification(ring.GetPublicKey(), generator.GenerateCertification(ring.GetPublicKey())));
    }

    /// <summary>
    /// Creates a generator for signatures that claim to be made by <paramref name="claimedKeyID"/> but are actually made by an unrelated key.
    /// </summary>
    private static PgpSignatureGenerator GetForgingGenerator(int signatureType, long claimedKeyID, long validSeconds = 0)
    {
        var generator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(signatureType, GenerateKeyPair().PrivateKey);
        var subpackets = new PgpSignatureSubpacketGenerator();
        subpackets.SetSignatureCreationTime(false, DateTime.UtcNow.AddMinutes(1)); // Newer than any genuine signature
        subpackets.SetIssuerKeyID(false, claimedKeyID);
        if (validSeconds != 0) subpackets.SetKeyExpirationTime(false, validSeconds);
        generator.SetHashedSubpackets(subpackets.Generate());
        return generator;
    }

    private static void ImportRing(IOpenPgp openPgp, PgpPublicKeyRing ring)
        => openPgp.ImportKey(new(ring.GetEncoded()));

    private static byte[] SignWith(PgpKeyPair key)
    {
        var generator = new PgpSignatureGenerator(PublicKeyAlgorithmTag.RsaGeneral, HashAlgorithmTag.Sha256);
        generator.InitSign(PgpSignature.BinaryDocument, key.PrivateKey);
        generator.Update(_data.Array!, _data.Offset, _data.Count);
        return generator.Generate().GetEncoded();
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
