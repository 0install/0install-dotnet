// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains test methods for <see cref="Icns"/>.
/// </summary>
public class IcnsTest
{
    /// <summary>
    /// Creates the header of a PNG file with the specified dimensions. Enough for <see cref="Icns"/>, which does not decode images.
    /// </summary>
    internal static byte[] FakePng(int width, int height)
    {
        byte[] data = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0];
        data[16] = (byte)(width >> 24); data[17] = (byte)(width >> 16); data[18] = (byte)(width >> 8); data[19] = (byte)width;
        data[20] = (byte)(height >> 24); data[21] = (byte)(height >> 16); data[22] = (byte)(height >> 8); data[23] = (byte)height;
        return data;
    }

    [Theory]
    [InlineData(128, "ic07")]
    [InlineData(256, "ic08")]
    [InlineData(200, "ic08")]
    [InlineData(4096, "ic10")]
    public void FromPng(int size, string expectedType)
    {
        byte[] png = FakePng(size, size);
        byte[] icns = Icns.FromPng(png);

        Encoding.ASCII.GetString(icns, 0, 4).Should().Be("icns");
        ReadBigEndian(icns, 4).Should().Be(icns.Length);
        Encoding.ASCII.GetString(icns, 8, 4).Should().Be(expectedType);
        ReadBigEndian(icns, 12).Should().Be(8 + png.Length);
        icns.Skip(16).Should().Equal(png);
    }

    [Fact]
    public void FromPngInvalid()
        => FluentActions.Invoking(() => Icns.FromPng([1, 2, 3])).Should().Throw<InvalidDataException>();

    [Fact]
    public void WriteCopiesIcns()
    {
        using var tempDir = new TemporaryDirectory("0install-test-icns");
        string source = Path.Combine(tempDir, "source.icns"), target = Path.Combine(tempDir, "target.icns");
        File.WriteAllBytes(source, Icns.FromPng(FakePng(128, 128)));

        Icns.Write(source, target);
        File.ReadAllBytes(target).Should().Equal(File.ReadAllBytes(source));
    }

    [Fact]
    public void WriteRejectsOtherFormats()
    {
        using var tempDir = new TemporaryDirectory("0install-test-icns");
        string source = Path.Combine(tempDir, "source.svg");
        File.WriteAllText(source, "<svg/>");

        FluentActions.Invoking(() => Icns.Write(source, Path.Combine(tempDir, "target.icns"))).Should().Throw<InvalidDataException>();
    }

    private static int ReadBigEndian(byte[] data, int offset)
        => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
}
