// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Store.Trust;

/// <summary>
/// Provides extension methods for <see cref="IOpenPgp"/> implementations.
/// </summary>
public static class OpenPgpExtensions
{
    /// <param name="openPgp">The <see cref="IOpenPgp"/> implementation.</param>
    extension(IOpenPgp openPgp)
    {
        /// <summary>
        /// Returns a specific secret key in the keyring.
        /// </summary>
        /// <param name="keyIDContainer">An object containing the key ID that identifies the keypair. May be the ID of a subkey, in which case its primary key is returned.</param>
        /// <exception cref="KeyNotFoundException">The specified key could not be found on the system.</exception>
        public OpenPgpSecretKey GetSecretKey(IKeyIDContainer keyIDContainer)
        {
            long keyID = (openPgp as BouncyCastle)?.GetPrimaryKeyID(keyIDContainer.KeyID) ?? keyIDContainer.KeyID;
            return openPgp.ListSecretKeys().FirstOrDefault(x => x.KeyID == keyID)
                ?? throw new KeyNotFoundException(Resources.UnableToFindSecretKey);
        }

        /// <summary>
        /// Returns a specific secret key in the keyring.
        /// </summary>
        /// <param name="keySpecifier">The key ID, fingerprint or any part of a user ID that identifies the keypair; <c>null</c> to use the default key.</param>
        /// <exception cref="KeyNotFoundException">The specified key could not be found on the system.</exception>
        public OpenPgpSecretKey GetSecretKey(string? keySpecifier = null)
        {
            #region Sanity checks
            if (openPgp == null) throw new ArgumentNullException(nameof(openPgp));
            #endregion

            var secretKeys = openPgp.ListSecretKeys().ToList();
            if (secretKeys is []) throw new KeyNotFoundException(Resources.UnableToFindSecretKey);

            if (string.IsNullOrEmpty(keySpecifier))
                return secretKeys[0];

            try
            {
                long keyID = OpenPgpUtils.ParseKeyID(keySpecifier);
                if (secretKeys.FirstOrDefault(x => x.KeyID == keyID) is {} key)
                    return key;
            }
            catch (FormatException)
            {}

            try
            {
                var fingerprint = OpenPgpUtils.ParseFingerprint(keySpecifier);
                if (secretKeys.FirstOrDefault(x => x.Fingerprint.Equals(fingerprint)) is {} key)
                    return key;
            }
            catch (FormatException)
            {}

            return secretKeys.FirstOrDefault(x => x.UserID.ContainsIgnoreCase(keySpecifier))
                ?? throw new KeyNotFoundException(Resources.UnableToFindSecretKey);
        }
    }
}
