// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// Serializes the property as an XML attribute containing its string representation.
/// </summary>
/// <param name="attributeName">The name of the XML attribute.</param>
/// <remarks>
/// Supports <see cref="Uri"/>s, lists of strings (space-separated) and types that have a constructor that parses the output of <see cref="object.ToString"/>.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class XmlStringAttributeAttribute(string attributeName) : XmlIgnoreAttribute
{
    /// <summary>
    /// The name of the XML attribute.
    /// </summary>
    public string AttributeName { get; } = attributeName;

    /// <summary>
    /// The string representation for which to omit the XML attribute. Automatically set to an empty string for nullable properties and lists.
    /// </summary>
    public string? DefaultValue { get; set; }

    /// <summary>
    /// The kinds of URIs to accept. Only applicable to properties of the type <see cref="Uri"/>.
    /// </summary>
    public UriKind UriKind { get; set; } = UriKind.Absolute;

    /// <summary>
    /// Show the generated string property in <c>PropertyGrid</c>s.
    /// When using this, the original property should be hidden via <c>[Browsable(false)</c>.
    /// Copies <c>[Category(...)]</c>, <c>[Description(...)]</c> and <c>[TypeConverter(...)]</c> from the original property.
    /// </summary>
    public bool ShowInPropertyGrid { get; set; }
}
