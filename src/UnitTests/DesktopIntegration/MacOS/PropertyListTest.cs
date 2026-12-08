// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains test methods for <see cref="PropertyList"/>.
/// </summary>
public class PropertyListTest
{
    [Fact]
    public void Format()
    {
        var dict = PropertyList.Dict();
        dict["String"] = "a<b";
        dict["True"] = true;
        dict["Integer"] = 15;
        dict["Array"] = new List<string> {"x"};

        PropertyList.ToXml(dict).Should().Be("""
                                             <?xml version="1.0" encoding="UTF-8"?>
                                             <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                                             <plist version="1.0">
                                               <dict>
                                                 <key>String</key>
                                                 <string>a&lt;b</string>
                                                 <key>True</key>
                                                 <true />
                                                 <key>Integer</key>
                                                 <integer>15</integer>
                                                 <key>Array</key>
                                                 <array>
                                                   <string>x</string>
                                                 </array>
                                               </dict>
                                             </plist>

                                             """.Replace("\r\n", "\n"));
    }

    [Fact]
    public void RoundTrip()
    {
        var nested = PropertyList.Dict();
        nested["Flag"] = false;
        var dict = PropertyList.Dict();
        dict["Name"] = "My App";
        dict["Nested"] = nested;
        dict["List"] = new List<object> {nested, "text"};

        var parsed = (Dictionary<string, object>)PropertyList.Parse(PropertyList.ToXml(dict));
        parsed.GetString("Name").Should().Be("My App");
        parsed.GetDicts("Nested").Should().BeEmpty();
        ((Dictionary<string, object>)parsed["Nested"]).GetBool("Flag").Should().BeFalse();
        parsed.GetDicts("List").Should().ContainSingle();
        parsed.GetStrings("List").Should().Equal("text");
    }

    [Fact]
    public void ParseIgnoresUnknownTypes()
    {
        var parsed = (Dictionary<string, object>)PropertyList.Parse("""
                                                                    <?xml version="1.0" encoding="UTF-8"?>
                                                                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                                                                    <plist version="1.0"><dict><key>Data</key><data>AAAA</data><key>Number</key><integer>42</integer></dict></plist>
                                                                    """);
        parsed["Data"].Should().Be("AAAA");
        parsed["Number"].Should().Be(42L);
    }

    [Fact]
    public void ParseInvalid()
        => FluentActions.Invoking(() => PropertyList.Parse("not xml")).Should().Throw<InvalidDataException>();
}
