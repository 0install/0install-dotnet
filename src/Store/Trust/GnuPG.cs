// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using NanoByte.Common.Native;

namespace ZeroInstall.Store.Trust;

/// <summary>
/// Provides access to the signature functions of GnuPG.
/// </summary>
/// <param name="homeDir">The GnuPG home dir to use.</param>
public partial class GnuPG(string homeDir) : IOpenPgp
{
    private readonly GpgLauncher _gpg = new(homeDir ?? throw new ArgumentNullException(nameof(homeDir)));

    // gpg --verify exits with non-zero codes for bad or unverifiable signatures, which are reported via --status-fd instead
    private readonly GpgLauncher _gpgVerify = new(homeDir) {IgnoreExitCode = true};

    /// <inheritdoc/>
    public IEnumerable<OpenPgpSignature> Verify(ArraySegment<byte> data, byte[] signature)
    {
        #region Sanity checks
        if (signature == null) throw new ArgumentNullException(nameof(signature));
        #endregion

        string output = VerifyInner(data, signature);

        try
        {
            return output.SplitMultilineText()
                         .Select(ParseSignatureLine)
                         .WhereNotNull()
                         .ToList();
        }
        #region Error handling
        catch (FormatException ex)
        {
            // Wrap exception since only certain exception types are allowed
            throw new IOException(ex.Message, ex);
        }
        #endregion
    }

    private string VerifyInner(ArraySegment<byte> data, byte[] signature)
    {
        using var signatureFile = new TemporaryFile("0install-sig");
        File.WriteAllBytes(signatureFile, signature);
        return RunWithDataFile(_gpgVerify, data, "--status-fd", "1", "--verify", signatureFile.Path);
    }

    /// <summary>
    /// Writes <paramref name="data"/> to a temporary file and runs gpg with the file's path appended to <paramref name="arguments"/>.
    /// </summary>
    private static string RunWithDataFile(GpgLauncher launcher, ArraySegment<byte> data, params string[] arguments)
    {
        using var dataFile = new TemporaryFile("0install-gpg");
        using (var stream = File.Create(dataFile))
            stream.Write(data.Array!, data.Offset, data.Count);
        return launcher.RunAndCapture([..arguments, dataFile.Path]);
    }

    /// <summary>
    /// Parses information about a signature from a console line.
    /// </summary>
    /// <param name="line">The console line containing the signature information.</param>
    /// <returns>The parsed signature representation; <c>null</c> if <paramref name="line"/> did not contain any signature information.</returns>
    /// <exception cref="FormatException"><paramref name="line"/> contains incorrectly formatted signature information.</exception>
    private static OpenPgpSignature? ParseSignatureLine(string line)
    {
        const int signatureTypeIndex = 1, fingerprintIndex = 2, timestampIndex = 4, primaryFingerprintIndex = 11, keyIDIndex = 2, errorCodeIndex = 7;

        var signatureParts = line.Split(' ');
        if (signatureParts.Length < signatureTypeIndex + 1) return null;
        switch (signatureParts[signatureTypeIndex])
        {
            case "VALIDSIG":
                if (signatureParts.Length != 12) throw new FormatException("Incorrect number of columns in VALIDSIG line.");
                // GnuPG has already checked that subkeys are validly bound to the primary key
                var fingerprint = OpenPgpUtils.ParseFingerprint(signatureParts[fingerprintIndex]);
                var primaryFingerprint = OpenPgpUtils.ParseFingerprint(signatureParts[primaryFingerprintIndex]);
                return new ValidSignature(
                    OpenPgpUtils.FingerprintToKeyID(primaryFingerprint),
                    primaryFingerprint,
                    Timestamp: new UnixTime(long.Parse(signatureParts[timestampIndex])))
                {
                    SubkeyFingerprint = fingerprint.Equals(primaryFingerprint) ? null : fingerprint
                };

            case "BADSIG":
                if (signatureParts.Length < 3) throw new FormatException("Incorrect number of columns in BADSIG line.");
                return new BadSignature(OpenPgpUtils.ParseKeyID(signatureParts[keyIDIndex]));

            case "ERRSIG":
                if (signatureParts.Length != 8) throw new FormatException("Incorrect number of columns in ERRSIG line.");
                return int.Parse(signatureParts[errorCodeIndex]) switch
                {
                    9 => new MissingKeySignature(OpenPgpUtils.ParseKeyID(signatureParts[keyIDIndex])),
                    _ => new ErrorSignature(OpenPgpUtils.ParseKeyID(signatureParts[keyIDIndex]))
                };

            default:
                return null;
        }
    }

    /// <inheritdoc/>
    public byte[] Sign(ArraySegment<byte> data, OpenPgpSecretKey secretKey, string? passphrase = null)
    {
        #region Sanity checks
        if (secretKey == null) throw new ArgumentNullException(nameof(secretKey));
        #endregion

        var arguments = new List<string>();
        if (!string.IsNullOrEmpty(passphrase)) arguments.AddRange(["--passphrase", passphrase]);
        arguments.AddRange(["--local-user", secretKey.FormatKeyID(), "--detach-sign", "--armor", "--output", "-"]);

        return Convert.FromBase64String(
            RunWithDataFile(_gpg, data, [..arguments])
               .GetRightPartAtFirstOccurrence(Environment.NewLine + Environment.NewLine)
               .GetLeftPartAtLastOccurrence(Environment.NewLine + "=")
               .ToUnixNewLine());
    }

    /// <inheritdoc/>
    public void ImportKey(ArraySegment<byte> data)
        => RunWithDataFile(_gpg, data, "--quiet", "--import");

    /// <inheritdoc/>
    public string ExportKey(IKeyIDContainer keyIDContainer)
    {
        #region Sanity checks
        if (keyIDContainer == null) throw new ArgumentNullException(nameof(keyIDContainer));
        #endregion

        string result = _gpg.RunAndCapture("--armor", "--export", keyIDContainer.FormatKeyID());
        return result.ToUnixNewLine() + "\n";
    }

    /// <inheritdoc/>
    public IEnumerable<OpenPgpSecretKey> ListSecretKeys()
    {
        string result = _gpg.RunAndCapture("--list-secret-keys", "--with-colons", "--fixed-list-mode", "--fingerprint");

        string[]? sec = null, fpr = null, uid = null;
        foreach (string line in result.SplitMultilineText())
        {
            var parts = line.Split(':');
            switch (parts[0])
            {
                case "sec":
                    // New element starting
                    if (sec != null && fpr != null && uid != null)
                        yield return ParseSecretKey(sec, fpr, uid);
                    sec = parts;
                    fpr = null;
                    uid = null;
                    break;

                case "fpr":
                    fpr = parts;
                    break;

                case "uid":
                    uid = parts;
                    break;
            }
        }

        if (sec != null && fpr != null && uid != null)
            yield return ParseSecretKey(sec, fpr, uid);
    }

    /// <inheritdoc/>
    public long? GetPrimaryKeyID(long keyID)
    {
        string result = _gpg.RunAndCapture("--list-secret-keys", "--with-colons", "--fixed-list-mode");

        long? primaryKeyID = null;
        foreach (string line in result.SplitMultilineText())
        {
            var parts = line.Split(':');
            if (parts.Length < 5) continue;
            switch (parts[0])
            {
                case "sec":
                    primaryKeyID = OpenPgpUtils.ParseKeyID(parts[4]);
                    if (primaryKeyID == keyID) return primaryKeyID;
                    break;

                case "ssb" when primaryKeyID != null && OpenPgpUtils.ParseKeyID(parts[4]) == keyID:
                    return primaryKeyID;
            }
        }
        return null;
    }

    private static OpenPgpSecretKey ParseSecretKey(string[] sec, string[] fpr, string[] uid)
        => new(
            OpenPgpUtils.ParseKeyID(sec[4]),
            OpenPgpUtils.ParseFingerprint(fpr[9]),
            UserID: uid[9]);

    /// <summary>
    /// Launches an interactive process for generating a new keypair.
    /// </summary>
    /// <returns>A handle that can be used to wait for the process to finish.</returns>
    /// <exception cref="IOException">The OpenPGP implementation could not be launched.</exception>
    public static Process GenerateKey() => new ProcessStartInfo
    {
        FileName =  "gpg",
        Arguments = "--gen-key"
    }.Start();
}
