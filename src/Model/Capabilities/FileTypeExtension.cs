// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text.RegularExpressions;

namespace ZeroInstall.Model.Capabilities;

/// <summary>
/// A specific file extension used to identify a file type.
/// </summary>
[Description("A specific file extension used to identify a file type.")]
[Serializable, XmlRoot("extension", Namespace = CapabilityList.XmlNamespace), XmlType("extension", Namespace = CapabilityList.XmlNamespace)]
[Equatable, Cloneable]
public partial class FileTypeExtension : XmlUnknown, ICloneable<FileTypeExtension>
{
    #region Constants
    /// <summary>
    /// Canonical <see cref="PerceivedType"/>.
    /// </summary>
    public const string TypeFolder = "folder", TypeText = "text", TypeImage = "image", TypeAudio = "audio", TypeVideo = "video", TypeCompressed = "compressed", TypeDocument = "document", TypeSystem = "system", TypeApplication = "application", TypeGameMedia = "gamemedia", TypeContacts = "contacts";
    #endregion

    /// <summary>
    /// The file extension including the leading dot (e.g., ".jpg").
    /// </summary>
    [Description("""The file extension including the leading dot (e.g., ".jpg").""")]
    [XmlAttribute("value")]
    public required string Value { get; set; }

    /// <summary>
    /// The MIME type associated with the file extension.
    /// </summary>
    [Description("""The MIME type associated with the file extension.""")]
    [XmlAttribute("mime-type"), DefaultValue("")]
    public string? MimeType { get; set; }

    /// <summary>
    /// Defines the broad category of file types this extension falls into.
    /// Well-known values on Windows are: folder, text, image, audio, video, compressed, document, system, application
    /// </summary>
    [Description("""Defines the broad category of file types this extension falls into. Well-known values on Windows are: folder, text, image, audio, video, compressed, document, system, application""")]
    [XmlAttribute("perceived-type"), DefaultValue("")]
    public string? PerceivedType { get; set; }

    #region Normalize
    private const string MimeTypePattern = @"^[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*\z";
#if NET
    [GeneratedRegex(MimeTypePattern)]
    private static partial Regex MimeTypeRegex();
#else
    private static readonly Regex _mimeTypeRegex = new(MimeTypePattern);
    private static Regex MimeTypeRegex() => _mimeTypeRegex;
#endif

    /// <summary>
    /// Converts legacy elements, sets default values, etc..
    /// </summary>
    /// <exception cref="InvalidDataException">A required property is not set or invalid.</exception>
    public void Normalize()
    {
        EnsureAttributeSafeID(Value, "value");
        if (!Value.StartsWithOrdinal(".")) Value = "." + Value;

        if (!string.IsNullOrEmpty(MimeType) && !MimeTypeRegex().IsMatch(MimeType))
            throw new InvalidDataException(string.Format(Resources.InvalidXmlAttributeOnTag, "mime-type", ToShortXml()) + " " + Resources.ShouldBeMimeType + " " + Resources.FoundInstead + " " + MimeType);
    }
    #endregion

    #region Conversion
    /// <summary>
    /// Returns the extension in the form "Value (MimeType)". Not safe for parsing!
    /// </summary>
    public override string ToString()
        => $"{Value} ({MimeType})";
    #endregion
}
