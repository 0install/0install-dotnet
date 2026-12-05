// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using NanoByte.Common.Streams;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Bcpg.Sig;
using Org.BouncyCastle.Security;

namespace ZeroInstall.Store.Trust;

/// <summary>
/// Provides access to the OpenPGP signature functions of Bouncy Castle.
/// </summary>
/// <param name="homeDir">The GnuPG home dir to use.</param>
public partial class BouncyCastle(string homeDir) : IOpenPgp
{
    /// <inheritdoc/>
    public IEnumerable<OpenPgpSignature> Verify(ArraySegment<byte> data, byte[] signature)
    {
        var signatureList = ParseObject<PgpSignatureList>(new MemoryStream(signature));

        var result = new OpenPgpSignature[signatureList.Count];
        for (int i = 0; i < result.Length; i++)
        {
            try
            {
                result[i] = Verify(data, signatureList[i]);
            }
            #region Error handling
            catch (Exception ex) when (ex is PgpException or SecurityUtilityException or InvalidDataException)
            {
                // Wrap exception since only certain exception types are allowed
                throw new SignatureException(Resources.InvalidSignature, ex);
            }
            #endregion
        }
        return result;
    }

    private OpenPgpSignature Verify(ArraySegment<byte> data, PgpSignature signature)
    {
        if (FindPublicKeyRing(signature.KeyId) is not {} ring)
            return new MissingKeySignature(signature.KeyId);

        var key = ring.GetPublicKey(signature.KeyId);
        signature.InitVerify(key);
        signature.Update(data.Array, data.Offset, data.Count);
        if (!signature.Verify())
        {
            var badSig = new BadSignature(signature.KeyId);
            Log.Warn(badSig.ToString());
            return badSig;
        }

        var primaryKey = ring.GetPublicKey();
        if (key.IsMasterKey)
        {
            if (!IsValidPrimaryKey(key, signature.CreationTime))
            {
                var errorSig = new ErrorSignature(signature.KeyId);
                Log.Warn($"{errorSig}: Primary key is revoked or was expired when the signature was created");
                return errorSig;
            }
            return new ValidSignature(key.KeyId, new OpenPgpFingerprint(key.GetFingerprint()), signature.CreationTime);
        }

        // Subkeys are only accepted if properly bound to the primary key, which is the identity users trust
        if (!IsValidSigningSubkey(primaryKey, key, signature.CreationTime))
        {
            var errorSig = new ErrorSignature(signature.KeyId);
            Log.Warn($"{errorSig}: Subkey is not validly bound to primary key {primaryKey.KeyId:X16} for signing");
            return errorSig;
        }
        return new ValidSignature(primaryKey.KeyId, new OpenPgpFingerprint(primaryKey.GetFingerprint()), signature.CreationTime)
        {
            SubkeyFingerprint = new(key.GetFingerprint())
        };
    }

    /// <inheritdoc/>
    public byte[] Sign(ArraySegment<byte> data, OpenPgpSecretKey secretKey, string? passphrase = null)
    {
        #region Sanity checks
        if (secretKey == null) throw new ArgumentNullException(nameof(secretKey));
        #endregion

        var pgpSecretKey = SelectSigningKey(secretKey.KeyID);
        var pgpPrivateKey = GetPrivateKey(pgpSecretKey, passphrase);

        var signatureGenerator = new PgpSignatureGenerator(pgpSecretKey.PublicKey.Algorithm, HashAlgorithmTag.Sha256);
        signatureGenerator.InitSign(PgpSignature.BinaryDocument, pgpPrivateKey);
        signatureGenerator.Update(data.Array, data.Offset, data.Count);
        return signatureGenerator.Generate().GetEncoded();
    }

    /// <summary>
    /// Selects the key to create signatures with.
    /// </summary>
    /// <param name="keyID">The ID of a primary key or of a specific subkey.</param>
    /// <returns>
    /// The subkey identified by <paramref name="keyID"/> if it is one.
    /// Otherwise, the primary key itself. Signing subkeys are not selected automatically, because older clients do not attribute their signatures to the primary key.
    /// </returns>
    /// <exception cref="KeyNotFoundException">The specified key could not be found on the system or is not usable for signing (e.g., revoked or expired).</exception>
    private PgpSecretKey SelectSigningKey(long keyID)
    {
        var secretRing = SecretBundle.GetSecretKeyRing(keyID)
                      ?? throw new KeyNotFoundException("Specified OpenPGP key not found on system");

        // Use public key data from the public keyring as well, since it may contain revocations missing from the secret keyring
        var publicRing = GetPublicKeyRing(keyID)!;
        var primaryKey = publicRing.GetPublicKey();
        var now = DateTime.UtcNow;

        if (primaryKey.KeyId != keyID)
        { // Caller explicitly asked for a subkey
            var subkey = secretRing.GetSecretKey(keyID);
            return !subkey.IsPrivateKeyEmpty && IsValidSigningSubkey(primaryKey, publicRing.GetPublicKey(keyID), now)
                ? subkey
                : throw new KeyNotFoundException("Specified OpenPGP subkey is not usable for signing (not bound to the primary key for signing, revoked, expired or secret key unavailable)");
        }

        var primarySecretKey = secretRing.GetSecretKey();
        return !primarySecretKey.IsPrivateKeyEmpty && IsValidPrimaryKey(primaryKey, now)
            ? primarySecretKey
            : throw new KeyNotFoundException("Specified OpenPGP key is not usable for signing (revoked, expired or secret key unavailable)");
    }

    /// <summary>
    /// Returns the ring in the public keyring that a specific key belongs to.
    /// </summary>
    /// <remarks>Anybody can add somebody else's public key to their own ring, so rings that merely contain the key are only used as a last resort.</remarks>
    /// <param name="keyID">The ID of a primary key or of a subkey.</param>
    private PgpPublicKeyRing? FindPublicKeyRing(long keyID)
    {
        var rings = PublicBundle.GetKeyRings().Where(x => x.GetPublicKey(keyID) != null).ToList();
        return rings.FirstOrDefault(x => x.GetPublicKey().KeyId == keyID)
            ?? rings.FirstOrDefault(x => GetSigningSubkeyBinding(x.GetPublicKey(), x.GetPublicKey(keyID)) != null)
            ?? rings.FirstOrDefault();
    }

    /// <summary>
    /// Returns the public key ring containing a specific key, combining data from the public and secret keyrings.
    /// </summary>
    /// <remarks>
    /// The public keyring takes precedence, since it may contain additional signatures such as revocations.
    /// Keys only present in the secret keyring (e.g., if the public keyring is missing or outdated) are added.
    /// </remarks>
    /// <param name="keyID">The ID of a primary key or of a subkey.</param>
    /// <returns>The public key ring; <c>null</c> if the key was found in neither keyring.</returns>
    private PgpPublicKeyRing? GetPublicKeyRing(long keyID)
    {
        var result = FindPublicKeyRing(GetPrimaryKeyID(keyID) ?? keyID); // Public keyring may contain the primary key but not the subkey
        if (SecretBundle.GetSecretKeyRing(keyID) is {} secretRing)
        {
            if (result?.GetPublicKey().KeyId != secretRing.GetSecretKey().KeyId) result = null; // Ignore foreign rings

            foreach (var key in secretRing.GetPublicKeys())
            {
                if (result == null) result = new PgpPublicKeyRing(key.GetEncoded()); // Primary key comes first
                else if (result.GetPublicKey(key.KeyId) == null) result = PgpPublicKeyRing.InsertPublicKey(result, key);
            }
        }
        return result;
    }

    /// <summary>
    /// Returns the IDs of all signing subkeys in an ASCII-armored public key ring that are bound to the primary key.
    /// </summary>
    /// <remarks>
    /// Expired subkeys are included because they may have been used to sign feeds while they were still valid.
    /// Revoked subkeys are included because clients need to be able to learn about the revocation.
    /// </remarks>
    /// <returns>The subkey IDs; empty if <paramref name="armoredKey"/> could not be parsed.</returns>
    internal static IEnumerable<long> GetSigningKeyIDs(string armoredKey)
    {
        try
        {
            var ring = ParseObject<PgpPublicKeyRing>(PgpUtilities.GetDecoderStream(new MemoryStream(Encoding.ASCII.GetBytes(armoredKey))));
            var primaryKey = ring.GetPublicKey();
            return ring.GetPublicKeys()
                       .Where(x => !x.IsMasterKey && GetSigningSubkeyBinding(primaryKey, x) != null)
                       .Select(x => x.KeyId)
                       .ToList();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or PgpException)
        {
            Log.Debug("Unable to determine signing subkeys of exported key", ex);
            return [];
        }
    }

    /// <summary>
    /// Determines whether <paramref name="subkey"/> is bound to <paramref name="primaryKey"/> for signing data and neither the subkey nor the primary key was revoked or expired at a specific point in time.
    /// </summary>
    private static bool IsValidSigningSubkey(PgpPublicKey primaryKey, PgpPublicKey subkey, DateTime time)
    {
        // A revoked or expired primary key invalidates all of its subkeys
        if (!IsValidPrimaryKey(primaryKey, time)) return false;

        if (subkey.GetSignaturesOfType(PgpSignature.SubkeyRevocation)
                  .Any(x => IsSignedBy(x, primaryKey, () => x.VerifyCertification(primaryKey, subkey))))
            return false;

        return GetSigningSubkeyBinding(primaryKey, subkey)?.GetHashedSubPackets() is {} subpackets
            && !IsExpired(subkey, subpackets.GetKeyExpirationTime(), time);
    }

    /// <summary>
    /// Returns the signature that binds <paramref name="subkey"/> to <paramref name="primaryKey"/> for signing data. Ignores revocation and expiration.
    /// </summary>
    /// <remarks>
    /// Requires a valid subkey binding signature by <paramref name="primaryKey"/> with the "sign data" key flag
    /// and an embedded primary key binding signature (back signature) by <paramref name="subkey"/>,
    /// so that nobody can claim somebody else's subkey (and its signatures) as their own.
    /// </remarks>
    /// <returns>The binding signature; <c>null</c> if the subkey is not validly bound for signing data.</returns>
    private static PgpSignature? GetSigningSubkeyBinding(PgpPublicKey primaryKey, PgpPublicKey subkey)
    {
        var binding = subkey.GetSignaturesOfType(PgpSignature.SubkeyBinding)
                            .OrderByDescending(x => x.CreationTime)
                            .FirstOrDefault(x => IsSignedBy(x, primaryKey, () => x.VerifyCertification(primaryKey, subkey)));

        // Version 3 signatures have no subpackets and therefore no key flags
        return binding?.GetHashedSubPackets() is {} subpackets
            && (subpackets.GetKeyFlags() & KeyFlags.SignData) != 0
            && HasValidBackSignature(binding, primaryKey, subkey)
            ? binding
            : null;
    }

    /// <summary>
    /// Determines whether <paramref name="primaryKey"/> was neither revoked nor expired at a specific point in time.
    /// </summary>
    /// <remarks>Revocations by designated revokers (i.e., other keys) are not supported.</remarks>
    private static bool IsValidPrimaryKey(PgpPublicKey primaryKey, DateTime time)
        => !primaryKey.GetSignaturesOfType(PgpSignature.KeyRevocation)
                      .Any(x => IsSignedBy(x, primaryKey, () => x.VerifyCertification(primaryKey)))
        && !IsExpired(primaryKey, GetPrimaryKeyValidSeconds(primaryKey), time);

    /// <summary>
    /// Returns the number of seconds after its creation until <paramref name="primaryKey"/> expires; 0 for never.
    /// </summary>
    /// <remarks>Like GnuPG, prefers the expiration time in direct key signatures over that in user ID certifications.</remarks>
    private static long GetPrimaryKeyValidSeconds(PgpPublicKey primaryKey)
    {
        static long GetNewest(IEnumerable<PgpSignature> signatures)
            => signatures.OrderByDescending(x => x.CreationTime).FirstOrDefault()
                        ?.GetHashedSubPackets()?.GetKeyExpirationTime() ?? 0;

        long validSeconds = GetNewest(
            primaryKey.GetSignaturesOfType(PgpSignature.DirectKey)
                      .Where(x => IsSignedBy(x, primaryKey, () =>
                       {
                           // PgpSignature.VerifyCertification() does not support direct key signatures
                           byte[] keyData = primaryKey.PublicKeyPacket.GetEncodedContents();
                           x.Update(0x99, (byte)(keyData.Length >> 8), (byte)keyData.Length);
                           x.Update(keyData);
                           return x.Verify();
                       })));
        return validSeconds != 0
            ? validSeconds
            : GetNewest(
                from id in primaryKey.GetUserIds()
                from signature in primaryKey.GetSignaturesForId(id) ?? []
                where signature.IsCertification() && IsSignedBy(signature, primaryKey, () => signature.VerifyCertification(id, primaryKey))
                select signature);
    }

    private static bool IsExpired(PgpPublicKey key, long validSeconds, DateTime time)
        => validSeconds != 0 && key.CreationTime.AddSeconds(validSeconds) < time;

    /// <summary>
    /// Determines whether a signature on a key was really made by <paramref name="signer"/>.
    /// Needed because anybody can add arbitrary signatures to a public key before distributing it.
    /// </summary>
    /// <param name="signature">The signature to check.</param>
    /// <param name="signer">The key that is supposed to have created the signature.</param>
    /// <param name="verify">Verifies <paramref name="signature"/> against the signed data after it was initialized with <paramref name="signer"/>.</param>
    private static bool IsSignedBy(PgpSignature signature, PgpPublicKey signer, Func<bool> verify)
    {
        if (signature.KeyId != signer.KeyId) return false;

        try
        {
            signature.InitVerify(signer);
            return verify();
        }
        catch (Exception ex) when (ex is PgpException or GeneralSecurityException or SecurityUtilityException)
        {
            Log.Debug($"Unable to verify signature by {signer.KeyId:X16} on key", ex);
            return false;
        }
    }

    /// <summary>
    /// Determines whether a subkey binding signature contains a valid embedded primary key binding signature made by <paramref name="subkey"/>.
    /// </summary>
    private static bool HasValidBackSignature(PgpSignature binding, PgpPublicKey primaryKey, PgpPublicKey subkey)
    {
        IEnumerable<PgpSignature> EmbeddedSignatures(PgpSignatureSubpacketVector? subpackets)
        {
            if (subpackets?.GetEmbeddedSignatures() is not {} list) yield break;
            for (int i = 0; i < list.Count; i++)
                yield return list[i];
        }

        foreach (var backSig in EmbeddedSignatures(binding.GetHashedSubPackets()).Concat(EmbeddedSignatures(binding.GetUnhashedSubPackets())))
        {
            if (backSig.SignatureType == PgpSignature.PrimaryKeyBinding
             && IsSignedBy(backSig, subkey, () => backSig.VerifyCertification(primaryKey, subkey)))
                return true;
        }
        return false;
    }

    /// <inheritdoc/>
    public long? GetPrimaryKeyID(long keyID)
        => SecretBundle.GetSecretKeyRing(keyID)?.GetSecretKey().KeyId;

    private static PgpPrivateKey GetPrivateKey(PgpSecretKey secretKey, string? passphrase)
    {
        try
        {
            return secretKey.ExtractPrivateKey(passphrase?.ToCharArray());
        }
        catch (PgpException)
        {
            throw new WrongPassphraseException();
        }
    }

    /// <inheritdoc/>
    public void ImportKey(ArraySegment<byte> data)
    {
        var ring = ParseObject<PgpPublicKeyRing>(PgpUtilities.GetDecoderStream(data.ToStream()));
        var bundle = PublicBundle;

        if (bundle.GetKeyRings().FirstOrDefault(x => x.GetPublicKey().KeyId == ring.GetPublicKey().KeyId) is {} existingRing)
        {
            // Add new subkeys, extended expiration times, revocations, etc. without losing any existing ones
            try
            {
                ring = PgpPublicKeyRing.Join(existingRing, RemoveKnownVersion3Signatures(ring, existingRing));
            }
            catch (Exception ex) when (ex is ArgumentException or PgpException)
            {
                throw new InvalidDataException($"Unable to merge with existing key {existingRing.GetPublicKey().KeyId:X16}", ex);
            }
            if (ring.GetEncoded().SequenceEqual(existingRing.GetEncoded())) return;

            bundle = PgpPublicKeyRingBundle.RemovePublicKeyRing(bundle, existingRing);
        }

        PublicBundle = PgpPublicKeyRingBundle.AddPublicKeyRing(bundle, ring);
    }

    /// <summary>
    /// Removes version 3 signatures from <paramref name="ring"/> that are also present in <paramref name="existingRing"/>.
    /// </summary>
    /// <remarks><see cref="PgpPublicKeyRing.Join(PgpPublicKeyRing,PgpPublicKeyRing)"/> fails for version 3 signatures present in both rings, because it tries to merge their non-existent subpackets.</remarks>
    private static PgpPublicKeyRing RemoveKnownVersion3Signatures(PgpPublicKeyRing ring, PgpPublicKeyRing existingRing)
    {
        foreach (var key in ring.GetPublicKeys().ToList())
        {
            if (existingRing.GetPublicKey(key.KeyId) is not {} existingKey) continue;

            var knownSignatures = key.GetSignatures()
                                     .Where(x => x.Version < 4 && existingKey.GetSignatures().Any(y => PgpSignature.IsSignatureEncodingEqual(x, y)))
                                     .ToList();
            if (knownSignatures is []) continue;

            ring = PgpPublicKeyRing.InsertPublicKey(ring, knownSignatures.Aggregate(key, PgpPublicKey.RemoveCertification));
        }
        return ring;
    }

    /// <inheritdoc/>
    public string ExportKey(IKeyIDContainer keyIDContainer)
    {
        #region Sanity checks
        if (keyIDContainer == null) throw new ArgumentNullException(nameof(keyIDContainer));
        #endregion

        // Export the entire ring (primary key plus subkeys, including revocations) so clients can verify signatures made by subkeys
        var ring = GetPublicKeyRing(keyIDContainer.KeyID)
                ?? throw new KeyNotFoundException("Specified OpenPGP key not found on system");

        var output = new MemoryStream();
        using (var armored = new ArmoredOutputStream(output))
        {
            // Omit data that is only intended for the local keyring (non-exportable signatures and trust packets)
            foreach (var key in ring.GetPublicKeys())
            {
                if (key.IsMasterKey) key.Encode(armored, forTransfer: true);
                else
                { // PgpPublicKey.Encode() ignores forTransfer for signatures on subkeys
                    new BcpgOutputStream(armored).WritePacket(key.PublicKeyPacket);
                    foreach (var signature in key.GetSignatures())
                        signature.Encode(armored, forTransfer: true);
                }
            }
        }
        return output.ReadToString(Encoding.ASCII).ToUnixNewLine();
    }

    /// <inheritdoc/>
    public IEnumerable<OpenPgpSecretKey> ListSecretKeys()
        => from PgpSecretKeyRing ring in SecretBundle.GetKeyRings()
           select ring.GetSecretKey() into key
           select new OpenPgpSecretKey(
               key.KeyId,
               new OpenPgpFingerprint(key.PublicKey.GetFingerprint()),
               key.UserIds.First());

    private static T ParseObject<T>(Stream stream) where T : PgpObject
    {
        try
        {
            return ParseObjects<T>(stream).FirstOrDefault()
                ?? throw new InvalidDataException($"Unable to find instance of {typeof(T).Name} in stream");
        }
        #region Error handling
        catch (IOException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
        #endregion
    }

    private static IEnumerable<T> ParseObjects<T>(Stream stream) where T : PgpObject
    {
        var factory = new PgpObjectFactory(stream);

        while (factory.NextPgpObject() is {} obj)
        {
            if (obj is T target) yield return target;

            if (obj is PgpCompressedData compressed)
            {
                foreach (var result in ParseObjects<T>(compressed.GetDataStream()))
                    yield return result;
            }
        }
    }
}
