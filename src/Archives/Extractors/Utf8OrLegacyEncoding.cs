// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;

namespace ZeroInstall.Archives.Extractors;

/// <summary>
/// Decodes text as UTF-8 if it is valid UTF-8 and falls back to a legacy encoding otherwise.
/// </summary>
/// <param name="legacyEncoding">The encoding to use for text that is not valid UTF-8.</param>
internal sealed class Utf8OrLegacyEncoding(Encoding legacyEncoding) : Encoding
{
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private Encoding Detect(byte[] bytes, int index, int count)
    {
        try
        {
            _utf8.GetCharCount(bytes, index, count);
            return _utf8;
        }
        catch (DecoderFallbackException)
        {
            return legacyEncoding;
        }
    }

    public override int GetCharCount(byte[] bytes, int index, int count)
        => Detect(bytes, index, count).GetCharCount(bytes, index, count);

    public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        => Detect(bytes, byteIndex, byteCount).GetChars(bytes, byteIndex, byteCount, chars, charIndex);

    public override int GetMaxCharCount(int byteCount)
        => Math.Max(_utf8.GetMaxCharCount(byteCount), legacyEncoding.GetMaxCharCount(byteCount));

    public override int GetByteCount(char[] chars, int index, int count)
        => _utf8.GetByteCount(chars, index, count);

    public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        => _utf8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);

    public override int GetMaxByteCount(int charCount)
        => _utf8.GetMaxByteCount(charCount);
}
