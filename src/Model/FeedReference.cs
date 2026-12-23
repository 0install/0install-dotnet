// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// A linked feed that contains more implementations of this interface. Is treated by the solver as if it were part of the main feed.
/// </summary>
/// <seealso cref="Feed.Feeds"/>
[Description("A linked feed that contains more implementations of this interface. Is treated by the solver as if it were part of the main feed.")]
[Serializable, XmlRoot("feed", Namespace = Feed.XmlNamespace), XmlType("feed", Namespace = Feed.XmlNamespace)]
[Equatable, Cloneable]
public sealed partial class FeedReference : TargetBase, ICloneable<FeedReference>
{
    /// <summary>
    /// The URL or local path used to locate the feed.
    /// </summary>
    [Description("The URL or local path used to locate the feed.")]
    [XmlStringAttribute("src")]
    public required FeedUri Source { get; set; }

    #region Normalize
    /// <summary>
    /// Converts legacy elements, sets default values, etc..
    /// </summary>
    /// <exception cref="InvalidDataException">A required property is not set or invalid.</exception>
    public void Normalize()
        => EnsureAttribute(Source, "src");
    #endregion

    #region Conversion
    /// <summary>
    /// Returns the feed reference in the form "Source (Architecture, Languages)". Not safe for parsing!
    /// </summary>
    public override string ToString() => Languages.Count == 0
        ? $"{Source} ({Architecture})"
        : $"{Source} ({Architecture}, {Languages})";
    #endregion
}
