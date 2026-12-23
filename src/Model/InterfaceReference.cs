// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// A reference to an interface URI, e.g. for specifying which interface this feed implements or by which interface it is replaced.
/// </summary>
/// <seealso cref="Feed.FeedFor"/>
/// <seealso cref="Feed.ReplacedBy"/>
[Description("A reference to an interface URI, e.g. for specifying which interface this feed implements or by which interface it is replaced.")]
[Serializable, XmlRoot("feed-for", Namespace = Feed.XmlNamespace), XmlType("feed-for", Namespace = Feed.XmlNamespace)]
[Equatable, Cloneable]
public sealed partial class InterfaceReference : FeedElement, ICloneable<InterfaceReference>
{
    /// <summary>
    /// The URI used to locate the interface.
    /// </summary>
    [Description("The URI used to locate the interface.")]
    [XmlStringAttribute("interface", ShowInPropertyGrid = true), Browsable(false)]
    public required FeedUri Target { get; set; }

    #region Normalize
    /// <summary>
    /// Converts legacy elements, sets default values, etc..
    /// </summary>
    /// <exception cref="InvalidDataException">A required property is not set or invalid.</exception>
    public void Normalize()
        => EnsureAttribute(Target, "target");
    #endregion

    #region Conversion
    /// <summary>
    /// Returns the interface reference in the form "Target". Not safe for parsing!
    /// </summary>
    public override string ToString() => $"{Target}";
    #endregion
}
