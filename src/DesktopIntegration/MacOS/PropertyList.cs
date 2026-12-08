// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Xml;
using System.Xml.Linq;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Reads and writes Apple XML property lists.
/// </summary>
/// <seealso href="https://developer.apple.com/library/archive/documentation/Cocoa/Conceptual/PropertyLists/"/>
internal static class PropertyList
{
    /// <summary>
    /// Creates an empty dictionary with ordinal key comparison.
    /// </summary>
    public static Dictionary<string, object> Dict() => new(StringComparer.Ordinal);

    /// <summary>
    /// Serializes a value as an XML property list.
    /// </summary>
    public static string ToXml(object value)
    {
        var document = new XDocument(
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), ToElement(value)));
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + document.ToString().Replace("\r\n", "\n") + "\n";
    }

    private static XElement ToElement(object value)
        => value switch
        {
            string x => new("string", x),
            bool x => new(x ? "true" : "false"),
            int or long => new("integer", Convert.ToString(value, CultureInfo.InvariantCulture)),
            IDictionary<string, object> dict => new("dict", dict.SelectMany(x => new[] {new XElement("key", x.Key), ToElement(x.Value)})),
            IEnumerable<string> list => new("array", list.Select(ToElement)),
            IEnumerable<object> list => new("array", list.Select(ToElement)),
            _ => throw new ArgumentException($"Unsupported property list type: {value.GetType()}", nameof(value))
        };

    /// <summary>
    /// Parses an XML property list.
    /// </summary>
    /// <exception cref="InvalidDataException">The property list is invalid or uses an unsupported format (e.g. binary).</exception>
    public static object Parse(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new() {DtdProcessing = DtdProcessing.Ignore, XmlResolver = null});
            var document = XDocument.Load(reader);
            return document.Root?.Elements().FirstOrDefault()?.To(FromElement)
                ?? throw new InvalidDataException("Empty property list");
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private static object FromElement(XElement element)
        => element.Name.LocalName switch
        {
            "string" => element.Value,
            "true" => true,
            "false" => false,
            "integer" => long.Parse(element.Value, CultureInfo.InvariantCulture),
            "array" => element.Elements().Select(FromElement).ToList(),
            "dict" => ParseDict(element),
            // Preserve unsupported types (e.g. data, date, real) as their raw text
            _ => element.Value
        };

    private static Dictionary<string, object> ParseDict(XElement element)
    {
        var dict = Dict();
        string? key = null;
        foreach (var child in element.Elements())
        {
            if (child.Name.LocalName == "key") key = child.Value;
            else if (key != null)
            {
                dict[key] = FromElement(child);
                key = null;
            }
        }
        return dict;
    }

    /// <summary>
    /// Loads a dictionary from an XML property list file.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="InvalidDataException">The file is not an XML property list containing a dictionary.</exception>
    public static Dictionary<string, object> LoadDict(string path)
        => Parse(File.ReadAllText(path)) as Dictionary<string, object>
        ?? throw new InvalidDataException($"{path} does not contain a dictionary");

    /// <summary>
    /// Saves a value to an XML property list file atomically.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while writing the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Save(object value, string path)
    {
        Log.Debug($"Writing property list: {path}");
        using var atomic = new AtomicWrite(path);
        File.WriteAllText(atomic.WritePath, ToXml(value));
        atomic.Commit();
    }

    /// <summary>
    /// Gets a string value from a dictionary; <c>null</c> if missing or not a string.
    /// </summary>
    public static string? GetString(this IDictionary<string, object> dict, string key)
        => dict.TryGetValue(key, out var value) ? value as string : null;

    /// <summary>
    /// Gets a boolean value from a dictionary; <c>false</c> if missing or not a boolean.
    /// </summary>
    public static bool GetBool(this IDictionary<string, object> dict, string key)
        => dict.TryGetValue(key, out var value) && value is true;

    /// <summary>
    /// Gets a string array from a dictionary; empty if missing.
    /// </summary>
    public static List<string> GetStrings(this IDictionary<string, object> dict, string key)
        => dict.TryGetValue(key, out var value) && value is IEnumerable<object> list
            ? list.OfType<string>().ToList()
            : [];

    /// <summary>
    /// Gets an array of dictionaries from a dictionary; empty if missing.
    /// </summary>
    public static List<Dictionary<string, object>> GetDicts(this IDictionary<string, object> dict, string key)
        => dict.TryGetValue(key, out var value) && value is IEnumerable<object> list
            ? list.OfType<Dictionary<string, object>>().ToList()
            : [];
}
