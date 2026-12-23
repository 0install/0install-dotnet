// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Net;

namespace ZeroInstall.Model;

/// <summary>
/// Represents a retrieval method that downloads data from the net.
/// </summary>
[XmlType("download-retrieval-method", Namespace = Feed.XmlNamespace)]
[Equatable, Cloneable]
public closed partial class DownloadRetrievalMethod : RetrievalMethod, IRecipeStep
{
    /// <summary>
    /// The URL to download the file from. Relative URLs are only allowed in local feed files.
    /// </summary>
    [Browsable(false)]
    [Description("The URL to download the file from. Relative URLs are only allowed in local feed files.")]
    [XmlStringAttribute("href", UriKind = UriKind.RelativeOrAbsolute, ShowInPropertyGrid = true)]
    public required Uri Href { get; set; }

    /// <summary>
    /// The size of the file in bytes. The file must have the given size or it will be rejected.
    /// </summary>
    [Description("The size of the file in bytes. The file must have the given size or it will be rejected.")]
    [XmlAttribute("size"), DefaultValue(0L)]
    public long Size { get; set; }

    /// <summary>
    /// The effective size of the file on the server.
    /// </summary>
    [XmlIgnore, Browsable(false)]
    public virtual long DownloadSize => Size;

    #region Normalize
    /// <inheritdoc cref="RetrievalMethod.Normalize"/>
    public override void Normalize(FeedUri? feedUri = null)
    {
        base.Normalize(feedUri);

        EnsureAttribute(Href, "href");
        if (feedUri != null)
            Href = ModelUtils.GetAbsoluteHref(Href, feedUri);

        if (Size < 0) throw new InvalidDataException(string.Format(Resources.InvalidXmlAttributeOnTag, "size", ToShortXml()));
    }
    #endregion
}
