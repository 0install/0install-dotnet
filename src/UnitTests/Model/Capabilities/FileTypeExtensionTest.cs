// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model.Capabilities;

/// <summary>
/// Contains test methods for <see cref="FileTypeExtension"/>.
/// </summary>
public class FileTypeExtensionTest
{
    [Theory]
    [InlineData("text/plain")]
    [InlineData("image/svg+xml")]
    [InlineData("application/vnd.ms-excel")]
    [InlineData("application/x-7z-compressed")]
    [InlineData("x-world/x-3dmf")]
    [InlineData("x-scheme-handler/foo")]
    public void NormalizeAcceptsMimeType(string mimeType)
    {
        var extension = new FileTypeExtension {Value = ".ext", MimeType = mimeType};
        extension.Normalize();
        extension.MimeType.Should().Be(mimeType);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("/plain")]
    [InlineData("text/")]
    [InlineData("-text/plain")]
    [InlineData("text/../plain")]
    [InlineData("text/plain/other")]
    [InlineData(@"text\plain")]
    [InlineData(@"text/plain\other")]
    [InlineData("text/plain;image/png")]
    [InlineData("text/plain other")]
    [InlineData("text/plain\n")]
    [InlineData("text/plain\nother")]
    public void NormalizeRejectsUnsafeMimeType(string mimeType)
        => new FileTypeExtension {Value = ".ext", MimeType = mimeType}
          .Invoking(x => x.Normalize())
          .Should().Throw<InvalidDataException>();

    [Theory]
    [InlineData("")]
    [InlineData("../txt")]
    [InlineData(@".txt\shell")]
    [InlineData(".txt\n")]
    public void NormalizeRejectsUnsafeValue(string value)
        => new FileTypeExtension {Value = value}
          .Invoking(x => x.Normalize())
          .Should().Throw<InvalidDataException>();
}
