// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;

namespace ZeroInstall.Store.Trust;

/// <summary>
/// Helper methods for <see cref="IKeyIDContainer"/> and <see cref="IFingerprintContainer"/>.
/// </summary>
public static class OpenPgpUtils
{
    /// <summary>
    /// Formats a key ID as a canonical string.
    /// </summary>
    public static string FormatKeyID(this IKeyIDContainer keyIDContainer)
    {
        #region Sanity checks
        if (keyIDContainer == null) throw new ArgumentNullException(nameof(keyIDContainer));
        #endregion

        return keyIDContainer.KeyID.ToString("x16").ToUpperInvariant();
    }

    /// <summary>
    /// Formats a key fingerprint as a canonical string.
    /// </summary>
    public static string FormatFingerprint(this IFingerprintContainer fingerprintContainer)
    {
        #region Sanity checks
        if (fingerprintContainer == null) throw new ArgumentNullException(nameof(fingerprintContainer));
        #endregion

        return BitConverter.ToString(fingerprintContainer.Fingerprint).Replace("-", "");
    }

    /// <summary>
    /// Parses a canonical string formatting of a key ID.
    /// </summary>
    /// <exception cref="FormatException">The string format is not valid.</exception>
    internal static long ParseKeyID(string keyID)
    {
        #region Sanity checks
        if (keyID == null) throw new ArgumentNullException(nameof(keyID));
        #endregion

        if (keyID.Length != 16) throw new FormatException("OpenPGP key ID string representation must be 16 characters long.");

        return Convert.ToInt64(keyID, fromBase: 16);
    }

    /// <summary>
    /// Parses a canonical string formatting of a key fingerprint.
    /// </summary>
    /// <exception cref="FormatException">The string format is not valid.</exception>
    internal static OpenPgpFingerprint ParseFingerprint(string fingerprint)
    {
        #region Sanity checks
        if (fingerprint == null) throw new ArgumentNullException(nameof(fingerprint));
        #endregion

        var result = new byte[fingerprint.Length / 2];
        for (int i = 0; i < result.Length; i++)
            result[i] = Convert.ToByte(fingerprint.Substring(i * 2, 2), 16);
        return new(result);
    }

    /// <summary>
    /// Extracts the key ID from a key fingerprint.
    /// </summary>
    internal static long FingerprintToKeyID(byte[] fingerprint)
    {
        #region Sanity checks
        if (fingerprint == null) throw new ArgumentNullException(nameof(fingerprint));
        #endregion

        // Extract lower 64 bits and treat as Big Endian
        unchecked
        {
            int i1 = (fingerprint[^8] << 24) | (fingerprint[^7] << 16) | (fingerprint[^6] << 8) | fingerprint[^5];
            int i2 = (fingerprint[^4] << 24) | (fingerprint[^3] << 16) | (fingerprint[^2] << 8) | fingerprint[^1];
            return ((long)i1 << 32) | (uint)i2;
        }
    }

    /// <summary>
    /// Exports an OpenPGP public key to a key file.
    /// </summary>
    /// <param name="openPgp">The OpenPGP-compatible system used to manage keys.</param>
    /// <param name="keyID">The key ID to get the public key for.</param>
    /// <param name="path">The directory to write the key file to.</param>
    /// <exception cref="UnauthorizedAccessException">The file could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the directory is not permitted.</exception>
    /// <exception cref="IOException">The specified <paramref name="keyID"/> could not be found on the system.</exception>
    /// <remarks>
    /// The key file is named after <paramref name="keyID"/>.
    /// Copies are written for each signing subkey as well (including expired and revoked ones), since clients download key files using the key ID found in the signature.
    /// Existing key files for subkeys that are no longer in the keyring are left untouched, so signatures made by rotated-out subkeys remain verifiable.
    /// </remarks>
    public static void DeployPublicKey(this IOpenPgp openPgp, IKeyIDContainer keyID, string path)
    {
        #region Sanity checks
        if (openPgp == null) throw new ArgumentNullException(nameof(openPgp));
        if (keyID == null) throw new ArgumentNullException(nameof(keyID));
        if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
        #endregion

        string key = openPgp.ExportKey(keyID);
        foreach (long id in BouncyCastle.GetSigningKeyIDs(key).Prepend(keyID.KeyID).Distinct())
        {
            File.WriteAllText(
                path: Paths.Combine(path, $"{id.ToString("x16").ToUpperInvariant()}.gpg"),
                contents: key,
                encoding: Encoding.ASCII);
        }
    }
}
