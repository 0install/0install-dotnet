// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

#if !MINIMAL
using NanoByte.Common.Streams;
using SharpCompress.Common;
using SharpCompress.Compressors.LZMA;
using ZeroInstall.Store.FileSystem;

namespace ZeroInstall.Archives.Extractors;

/// <summary>
/// Extracts LZMA-compressed TAR archives (.tar.lzma).
/// </summary>
/// <param name="handler">A callback object used when the user needs to be informed about IO tasks.</param>
/// <remarks>This class is immutable and thread-safe.</remarks>
public class TarLzmaExtractor(ITaskHandler handler) : TarExtractor(handler)
{
    static TarLzmaExtractor()
    {
        // Support large LZMA dictionaries (same is in SevenZipExtractor)
        DictionarySizeLimits.Lzma2 = 256L << 20;
    }

    /// <inheritdoc/>
    public override void Extract(IBuilder builder, Stream stream, string? subDir = null)
    {
        try
        {
            base.Extract(builder, LzmaStream.Create(properties: stream.Read(13), stream), subDir);
        }
        #region Error handling
        catch (Exception ex) when (ex is SharpCompressException or InvalidOperationException or IndexOutOfRangeException)
        {
            // Wrap exception since only certain exception types are allowed
            throw new IOException(Resources.ArchiveInvalid, ex);
        }
        #endregion
    }
}
#endif
