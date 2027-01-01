// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip;
using NanoByte.Common.Streams;
using NanoByte.Common.Values;
using ZeroInstall.Store.FileSystem;

namespace ZeroInstall.Archives.Extractors;

/// <summary>
/// Extracts ZIP archives (.zip).
/// </summary>
public class ZipExtractor(ITaskHandler handler) : ArchiveExtractor(handler)
{
    /// <summary>
    /// Handles file names without the ZIP Unicode flag. Many tools (e.g., Info-ZIP on Linux) write UTF-8 without setting this flag.
    /// Falls back to CP437, as defined by the ZIP specification.
    /// </summary>
    private static readonly StringCodec _stringCodec;

    static ZipExtractor()
    {
#if NET
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Required for CP437
#endif
        _stringCodec = StringCodec.FromEncoding(new Utf8OrLegacyEncoding(Encoding.GetEncoding(StringCodec.ZipSpecCodePage)));
    }

    /// <inheritdoc/>
    public override void Extract(IBuilder builder, Stream stream, string? subDir = null)
    {
        stream = stream.WithSeekBuffer(bufferSize: 16 * 1024 * 1024); // Must be large enough for the central directory

        try
        {
            ExtractFiles(new ZipInputStream(stream, _stringCodec) { IsStreamOwner = false }, subDir, builder);
        }
        #region Error handling
        catch (Exception ex) when (ex is SharpZipBaseException or InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            // Wrap exception since only certain exception types are allowed
            throw new IOException(Resources.ArchiveInvalid, ex);
        }
        #endregion

        try
        {
            ApplyCentral(new ZipFile(stream, leaveOpen: true, _stringCodec), subDir, builder);
        }
        catch (Exception ex)
        {
            Log.Warn("Unable to process ZIP central directory", ex);
        }
    }

    private void ExtractFiles(ZipInputStream zipStream, string? subDir, IBuilder builder)
    {
        while (zipStream.GetNextEntry() is {} entry)
        {
            Handler.CancellationToken.ThrowIfCancellationRequested();

            string? relativePath = NormalizePath(entry.Name, subDir);
            if (string.IsNullOrEmpty(relativePath)) continue;

            if (entry.IsDirectory)
                builder.AddDirectory(relativePath);
            else if (entry.IsFile)
            {
                try
                {
                    builder.AddFile(relativePath, zipStream.WithLength(entry.Size), GetTimestamp(entry));
                }
                #region Error handling
                catch (NullReferenceException ex) when (ex.Source == "ICSharpCode.SharpZipLib")
                {
                    // Wrap exception since only certain exception types are allowed
                    throw new IOException(Resources.ArchiveInvalid, ex);
                }
                #endregion
            }
        }
    }

    private static UnixTime GetTimestamp(ZipEntry entry)
    {
        var oldTimestamp = new ZipExtraData(entry.ExtraData).GetData<OldUnixExtraData>()?.ModificationTime;
        if (oldTimestamp.HasValue) return oldTimestamp.Value;

        // Special-case handling for unset/default timestamps to match behavior of Info-ZIP
        if (entry.DateTime == new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            return entry.DateTime - TimeSpan.FromDays(1);

        return entry.DateTime;
    }

    private static void ApplyCentral(ZipFile zipFile, string? subDir, IBuilder builder)
    {
        for (int i = 0; i < zipFile.Count; i++)
        {
            var entry = zipFile[i];

            string? relativePath = NormalizePath(entry.Name, subDir);
            if (string.IsNullOrEmpty(relativePath)) continue;

            if (entry.IsDirectory)
                builder.AddDirectory(relativePath);
            else if (entry.IsFile)
            {
                if (IsSymlink(entry))
                    builder.TurnIntoSymlink(relativePath);
                else if (IsExecutable(entry))
                    builder.MarkAsExecutable(relativePath);
            }
        }
    }

    /// <summary>
    /// The default <see cref="ZipEntry.ExternalFileAttributes"/>.
    /// </summary>
    public const int DefaultAttributes = (6 << 22) + (4 << 19) + (4 << 16); // Octal: 644

    /// <summary>
    /// The <see cref="ZipEntry.ExternalFileAttributes"/> that indicate a ZIP entry is a symlink.
    /// </summary>
    public const int SymlinkAttributes = 0xA000 << 16; // Octal: 120000

    /// <summary>
    /// The bits of <see cref="ZipEntry.ExternalFileAttributes"/> that indicate the Unix file type.
    /// </summary>
    private const int FileTypeMask = 0xF000 << 16; // Octal: 170000

    /// <summary>
    /// Determines whether a <see cref="ZipEntry"/> was created on a Unix-system as a symlink.
    /// </summary>
    private static bool IsSymlink(ZipEntry entry)
        => (entry.HostSystem == (int)HostSystemID.Unix)
        && (entry.ExternalFileAttributes & FileTypeMask) == SymlinkAttributes;

    /// <summary>
    /// The <see cref="ZipEntry.ExternalFileAttributes"/> that indicate a ZIP entry is an executable file.
    /// </summary>
    public const int ExecuteAttributes = (1 << 22) + (1 << 19) + (1 << 16); // Octal: 111

    /// <summary>
    /// Determines whether a <see cref="ZipEntry"/> was created on a Unix-system with the executable flag set.
    /// </summary>
    private static bool IsExecutable(ZipEntry entry)
        => (entry.HostSystem == (int)HostSystemID.Unix)
        && (entry.ExternalFileAttributes & ExecuteAttributes) > 0; // Check if anybody is allowed to execute
}
