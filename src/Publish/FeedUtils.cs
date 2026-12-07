// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Xml;
using NanoByte.Common.Streams;
using ZeroInstall.Store.Trust;
using StoreFeedUtils = ZeroInstall.Store.Feeds.FeedUtils;

namespace ZeroInstall.Publish;

/// <summary>
/// Helper methods for manipulating <see cref="Feed"/>s.
/// </summary>
public static class FeedUtils
{
    /// <summary>
    /// Writes an XSL stylesheet with its accompanying CSS file unless there is already an XSL in place.
    /// </summary>
    /// <param name="path">The directory to write the stylesheet files to.</param>
    /// <param name="name">The name of the stylesheet to deploy. Must be "feed" or "catalog".</param>
    /// <exception cref="IOException">Failed to write the stylesheet files.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the directory is not permitted.</exception>
    public static void DeployStylesheet(string path, [Localizable(false)] string name)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
        #endregion

        if (!File.Exists(Paths.Combine(path, $"{name}.xsl")))
        {
            DeployEmbeddedFile($"{name}.xsl", path);
            DeployEmbeddedFile($"{name}.css", path);
            switch (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            {
                case "de":
                    DeployEmbeddedFile($"{name}.xsl.de", path);
                    break;
            }
        }
    }

    private static void DeployEmbeddedFile(string fileName, string targetDir)
        => typeof(FeedUtils).CopyEmbeddedToFile(fileName, Paths.Combine(targetDir, fileName));

    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    /// <summary>
    /// The URL of a JavaScript polyfill that applies XSL stylesheets in browsers without native XSLT support.
    /// </summary>
    public const string XsltPolyfillUrl = "https://cdn.jsdelivr.net/npm/xslt-polyfill@1.0.31/xslt-polyfill.min.js";

    /// <summary>
    /// Adds a <c>&lt;script&gt;</c> element to the root of a feed or catalog stream that loads <see cref="XsltPolyfillUrl"/>.
    /// Replaces any existing <c>&lt;script&gt;</c> elements on the root.
    /// </summary>
    /// <param name="stream">The seekable stream containing the feed or catalog. Is rewritten in place.</param>
    /// <exception cref="XmlException">The stream does not contain valid XML.</exception>
    public static void AddXsltPolyfill(Stream stream)
    {
        #region Sanity checks
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        #endregion

        var doc = new XmlDocument {PreserveWhitespace = true};
        stream.Position = 0;
        doc.Load(stream);

        var root = doc.DocumentElement!;
        foreach (var existing in root.ChildNodes.OfType<XmlElement>().Where(x => x is {NamespaceURI: XhtmlNamespace, LocalName: "script"}).ToList())
        {
            if (existing.PreviousSibling is XmlWhitespace whitespace) root.RemoveChild(whitespace);
            root.RemoveChild(existing);
        }

        var script = doc.CreateElement("script", XhtmlNamespace);
        script.SetAttribute("src", XsltPolyfillUrl);
        var firstChild = root.FirstChild;
        root.InsertBefore(script, firstChild);
        if (firstChild is XmlWhitespace indentation)
            root.InsertBefore(doc.CreateWhitespace(indentation.Value), script); // Keep the existing indentation

        stream.Position = 0;
        stream.SetLength(0);
        using (var writer = XmlWriter.Create(stream, new() {CloseOutput = false, Encoding = EncodingUtils.Utf8, NewLineChars = "\n"}))
            doc.Save(writer);
    }

    /// <summary>
    /// Adds a Base64 signature to a feed or catalog stream.
    /// </summary>
    /// <param name="stream">The feed or catalog to sign.</param>
    /// <param name="secretKey">The secret key to use for signing the file.</param>
    /// <param name="passphrase">The passphrase to use to unlock the key.</param>
    /// <param name="openPgp">The OpenPGP-compatible system used to create signatures.</param>
    /// <exception cref="IOException">The file could not be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">Read or write access to the file is not permitted.</exception>
    /// <exception cref="KeyNotFoundException">The specified <paramref name="secretKey"/> could not be found on the system.</exception>
    /// <exception cref="WrongPassphraseException"><paramref name="passphrase"/> was incorrect.</exception>
    /// <remarks>
    /// The file is not parsed before signing; invalid XML files are signed as well.
    /// The existing file must end with a line break.
    /// Old signatures are not removed.
    /// </remarks>
    public static void SignFeed(Stream stream, OpenPgpSecretKey secretKey, string? passphrase, IOpenPgp openPgp)
    {
        #region Sanity checks
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (secretKey == null) throw new ArgumentNullException(nameof(secretKey));
        if (openPgp == null) throw new ArgumentNullException(nameof(openPgp));
        #endregion

        // Calculate the signature in-memory
        var signature = openPgp.Sign(stream.ReadAll(), secretKey, passphrase);

        // Add the signature to the end of the file
        var writer = new StreamWriter(stream, EncodingUtils.Utf8) {NewLine = "\n"};
        writer.Write(StoreFeedUtils.SignatureBlockStart);
        writer.WriteLine(Convert.ToBase64String(signature));
        writer.Write(StoreFeedUtils.SignatureBlockEnd);
        writer.Flush();
    }

    /// <summary>
    /// Determines the key used to sign a feed or catalog file. Only uses the first signature if more than one is present.
    /// </summary>
    /// <param name="path">The feed or catalog file to check for signatures.</param>
    /// <param name="openPgp">The OpenPGP-compatible system used to validate the signatures.</param>
    /// <returns>The key used to sign the file; <c>null</c> if the file was not signed.</returns>
    /// <exception cref="FileNotFoundException">The file file could not be found.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    public static OpenPgpSecretKey? GetKey(string path, IOpenPgp openPgp)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
        if (openPgp == null) throw new ArgumentNullException(nameof(openPgp));
        #endregion

        try
        {
            var signatures = StoreFeedUtils.GetSignatures(openPgp, File.ReadAllBytes(path)).ToList();
            var signature = signatures.OfType<ValidSignature>().FirstOrDefault()
                         ?? (OpenPgpSignature?)signatures.OfType<ErrorSignature>().FirstOrDefault(); // e.g., made by a subkey that has since been revoked
            if (signature == null) return null;

            return openPgp.GetSecretKey(signature);
        }
        #region Error handling
        catch (KeyNotFoundException)
        {
            Log.Info(Resources.SecretKeyNotInKeyring);
            return null;
        }
        catch (SignatureException ex)
        {
            Log.Error(ex);
            return null;
        }
        #endregion
    }
}
