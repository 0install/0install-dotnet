// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// Restricts the set of versions from which the injector may choose an <see cref="Implementation"/>.
/// </summary>
[Description("Restricts the set of versions from which the injector may choose an implementation.")]
[Serializable, XmlRoot("constraint", Namespace = Feed.XmlNamespace), XmlType("constraint", Namespace = Feed.XmlNamespace)]
[Equatable, Cloneable]
public partial class Constraint : FeedElement, ICloneable<Constraint>
{
    /// <summary>
    /// This is the lowest-numbered version that can be chosen.
    /// </summary>
    [Description("This is the lowest-numbered version that can be chosen.")]
    [XmlStringAttribute("not-before")]
    public ImplementationVersion? NotBefore { get; set; }

    /// <summary>
    /// This version and all later versions are unsuitable.
    /// </summary>
    [Description("This version and all later versions are unsuitable.")]
    [XmlStringAttribute("before")]
    public ImplementationVersion? Before { get; set; }

    #region Conversion
    /// <summary>
    /// Returns the constraint in the form "NotBefore =&lt; Ver %lt; Before". Not safe for parsing!
    /// </summary>
    public override string ToString() => $"{NotBefore} =< Ver < {Before}";
    #endregion
}
