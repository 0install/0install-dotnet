// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using NanoByte.Common.Native;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Provides icons in the Apple Icon Image format (ICNS) used by app bundles.
/// </summary>
internal static class Icns
{
    private static readonly byte[] _icnsMagic = "icns"u8.ToArray();
    private static readonly byte[] _pngMagic = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// The ICNS element types that can hold PNG data, by pixel size.
    /// </summary>
    private static readonly (int size, string type)[] _pngTypes = [(16, "icp4"), (32, "icp5"), (64, "icp6"), (128, "ic07"), (256, "ic08"), (512, "ic09"), (1024, "ic10")];

    /// <summary>
    /// Returns the local path of the best icon for a command in a format that can be used on macOS; <c>null</c> if there is none.
    /// </summary>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading the icon.</exception>
    public static string? GetIconPath(FeedTarget target, string? command, IIconStore iconStore)
    {
        string[] mimeTypes = [Icon.MimeTypeIcns, Icon.MimeTypePng];
        Icon? Find(IEnumerable<Icon> icons) => mimeTypes.Select(icons.GetIcon).FirstOrDefault(x => x != null);

        return (target.Feed.GetEntryPoint(command.EmptyAsNull())?.Icons.To(Find) ?? Find(target.Feed.Icons))
           ?.To(iconStore.GetFresh);
    }

    /// <summary>
    /// Writes an icon to an ICNS file, converting it if necessary.
    /// </summary>
    /// <param name="sourcePath">The path of an ICNS or PNG file.</param>
    /// <param name="targetPath">The path of the ICNS file to write.</param>
    /// <exception cref="IOException">A problem occurred while reading or writing a file.</exception>
    /// <exception cref="InvalidDataException"><paramref name="sourcePath"/> is neither an ICNS nor a PNG file.</exception>
    public static void Write(string sourcePath, string targetPath)
    {
        byte[] data = File.ReadAllBytes(sourcePath);
        if (StartsWith(data, _icnsMagic))
        {
            File.WriteAllBytes(targetPath, data);
            return;
        }

        if (!StartsWith(data, _pngMagic)) throw new InvalidDataException($"{sourcePath} is neither an ICNS nor a PNG file");
        if (UnixUtils.IsMacOSX && !IsStandardSize(data)) data = Resize(sourcePath, data);
        File.WriteAllBytes(targetPath, FromPng(data));
    }

    /// <summary>
    /// Wraps PNG data in an ICNS container.
    /// </summary>
    /// <exception cref="InvalidDataException"><paramref name="png"/> is not a valid PNG file.</exception>
    public static byte[] FromPng(byte[] png)
    {
        var (width, height) = GetPngSize(png);
        int size = Math.Max(width, height);
        string type = _pngTypes.FirstOrDefault(x => x.size >= size).type ?? _pngTypes[^1].type;

        using var stream = new MemoryStream();
        stream.Write(_icnsMagic, 0, 4);
        WriteBigEndian(stream, 8 + 8 + png.Length);
        stream.Write(Encoding.ASCII.GetBytes(type), 0, 4);
        WriteBigEndian(stream, 8 + png.Length);
        stream.Write(png, 0, png.Length);
        return stream.ToArray();
    }

    /// <summary>
    /// Reads the dimensions of a PNG image from its header.
    /// </summary>
    /// <exception cref="InvalidDataException"><paramref name="png"/> is not a valid PNG file.</exception>
    public static (int width, int height) GetPngSize(byte[] png)
    {
        // Signature (8 bytes), IHDR length (4 bytes), "IHDR" (4 bytes), width (4 bytes), height (4 bytes)
        if (png.Length < 24 || !StartsWith(png, _pngMagic) || Encoding.ASCII.GetString(png, 12, 4) != "IHDR")
            throw new InvalidDataException("Not a valid PNG file");
        return (ReadBigEndian(png, 16), ReadBigEndian(png, 20));
    }

    private static bool IsStandardSize(byte[] png)
    {
        var (width, height) = GetPngSize(png);
        return width == height && _pngTypes.Any(x => x.size == width);
    }

    /// <summary>
    /// Scales and pads a PNG image to the next standard square size using the macOS <c>sips</c> tool.
    /// </summary>
    private static byte[] Resize(string sourcePath, byte[] png)
    {
        var (width, height) = GetPngSize(png);
        int size = _pngTypes.FirstOrDefault(x => x.size >= Math.Max(width, height)).size;
        if (size == 0) size = _pngTypes[^1].size;
        string sizeString = size.ToString(CultureInfo.InvariantCulture);

        using var tempDir = new TemporaryDirectory("0install-icns");
        string tempPath = Path.Combine(tempDir, "icon.png");
        try
        {
            new ProcessLauncher("/usr/bin/sips").RunAndCapture("-Z", sizeString, "-p", sizeString, sizeString, sourcePath, "--out", tempPath);
            return File.ReadAllBytes(tempPath);
        }
        catch (Exception ex) when (ex is IOException or ExitCodeException)
        {
            Log.Info($"Unable to resize {sourcePath}", ex);
            return png;
        }
    }

    private static bool StartsWith(byte[] data, byte[] prefix)
        => data.Length >= prefix.Length && data.Take(prefix.Length).SequenceEqual(prefix);

    private static int ReadBigEndian(byte[] data, int offset)
        => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    private static void WriteBigEndian(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}
