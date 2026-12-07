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
        if (PublicBundle.GetPublicKeyRing(signature.KeyId) is not {} ring)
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
                Log.Warn($"{errorSig}: Primary key was revoked or expired when the signature was created");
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
    /// Otherwise, the newest valid signing subkey of the primary key, or the primary key itself if there is none.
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
        bool IsUsable(PgpSecretKey key)
            => !key.IsPrivateKeyEmpty
            && (key.IsMasterKey
                   ? IsValidPrimaryKey(primaryKey, now)
                   : IsValidSigningSubkey(primaryKey, publicRing.GetPublicKey(key.KeyId), now));

        if (primaryKey.KeyId != keyID)
        { // Caller explicitly asked for a subkey
            var subkey = secretRing.GetSecretKey(keyID);
            return IsUsable(subkey)
                ? subkey
                : throw new KeyNotFoundException("Specified OpenPGP subkey is not usable for signing (not bound to the primary key for signing, revoked or expired)");
        }

        return secretRing.GetSecretKeys()
                         .Where(x => !x.IsMasterKey && IsUsable(x))
                         .OrderByDescending(x => x.PublicKey.CreationTime)
                         .FirstOrDefault()
            ?? (IsUsable(secretRing.GetSecretKey())
                   ? secretRing.GetSecretKey()
                   : throw new KeyNotFoundException("Specified OpenPGP key has no usable signing key (revoked, expired or secret key unavailable)"));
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
        var result = PublicBundle.GetPublicKeyRing(keyID);
        if (SecretBundle.GetSecretKeyRing(keyID) is {} secretRing)
        {
            foreach (var key in secretRing.GetPublicKeys())
            {
                if (result == null) result = new PgpPublicKeyRing(key.GetEncoded()); // Primary key comes first
                else if (result.GetPublicKey(key.KeyId) == null) result = PgpPublicKeyRing.InsertPublicKey(result, key);
            }
        }
        return result;
    }

    /// <summary>
    /// Returns the IDs of all signing subkeys in an ASCII-armored public key ring that are bound to the primary key and not revoked.
    /// </summary>
    /// <remarks>
    /// Expired subkeys are included because they may have been used to sign feeds while they were still valid.
    /// </remarks>
    /// <returns>The subkey IDs; empty if <paramref name="armoredKey"/> could not be parsed.</returns>
    internal static IEnumerable<long> GetSigningKeyIDs(string armoredKey)
    {
        try
        {
            var ring = ParseObject<PgpPublicKeyRing>(PgpUtilities.GetDecoderStream(new MemoryStream(Encoding.ASCII.GetBytes(armoredKey))));
            var primaryKey = ring.GetPublicKey();
            return ring.GetPublicKeys()
                       .Where(x => !x.IsMasterKey && IsValidSigningSubkey(primaryKey, x, time: null))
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
    /// <param name="primaryKey">The primary key.</param>
    /// <param name="subkey">The subkey to check.</param>
    /// <param name="time">The point in time to check validity for; <c>null</c> to ignore expiration.</param>
    /// <remarks>
    /// Requires a valid subkey binding signature by <paramref name="primaryKey"/> with the "sign data" key flag
    /// and an embedded primary key binding signature (back signature) by <paramref name="subkey"/>,
    /// so that nobody can claim somebody else's subkey (and its signatures) as their own.
    /// </remarks>
    private static bool IsValidSigningSubkey(PgpPublicKey primaryKey, PgpPublicKey subkey, DateTime? time)
    {
        // A revoked or expired primary key invalidates all of its subkeys
        if (!IsValidPrimaryKey(primaryKey, time)) return false;

        if (subkey.HasRevocation()) return false;

        var binding = subkey.GetSignaturesOfType(PgpSignature.SubkeyBinding)
                            .Where(x => x.KeyId == primaryKey.KeyId)
                            .OrderByDescending(x => x.CreationTime)
                            .FirstOrDefault();
        if (binding == null) return false;

        try
        {
            binding.InitVerify(primaryKey);
            if (!binding.VerifyCertification(primaryKey, subkey)) return false;

            var subpackets = binding.GetHashedSubPackets();
            if ((subpackets.GetKeyFlags() & KeyFlags.SignData) == 0) return false;

            long validSeconds = subpackets.GetKeyExpirationTime();
            if (time != null && validSeconds != 0 && subkey.CreationTime.AddSeconds(validSeconds) < time) return false;

            return HasValidBackSignature(binding, primaryKey, subkey);
        }
        catch (PgpException)
        {
            return false;
        }
    }

    /// <summary>
    /// Determines whether <paramref name="primaryKey"/> was neither revoked nor expired at a specific point in time.
    /// </summary>
    /// <param name="primaryKey">The primary key to check.</param>
    /// <param name="time">The point in time to check validity for; <c>null</c> to ignore expiration.</param>
    private static bool IsValidPrimaryKey(PgpPublicKey primaryKey, DateTime? time)
    {
        if (primaryKey.HasRevocation()) return false;
        long validSeconds = primaryKey.GetValidSeconds();
        return time == null || validSeconds == 0 || primaryKey.CreationTime.AddSeconds(validSeconds) >= time;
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
            if (backSig.SignatureType != PgpSignature.PrimaryKeyBinding || backSig.KeyId != subkey.KeyId) continue;
            backSig.InitVerify(subkey);
            if (backSig.VerifyCertification(primaryKey, subkey)) return true;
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
        try
        {
            PublicBundle = PgpPublicKeyRingBundle.AddPublicKeyRing(PublicBundle, ring);
        }
        catch (ArgumentException)
        {
            // Bundle already contains key
        }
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
            ring.Encode(armored);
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
