// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.DesktopIntegration.Unix;
using ZeroInstall.Model.Capabilities;
using Capabilities = ZeroInstall.Model.Capabilities;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains test methods for the classes implementing desktop integration on macOS.
/// </summary>
public class MacOSTest
{
    private static readonly FeedTarget _target = new(new("http://example.com/a.xml"), new() {Name = "MyApp"});

    [Fact]
    public void FileTypeHandler()
    {
        var fileType = new Capabilities.FileType
        {
            ID = "my type",
            Descriptions = {"My type"},
            Extensions = {new() {Value = ".zeroinstalltest", MimeType = "application/x-zeroinstall-test"}, new() {Value = ".ZEROINSTALLTEST"}}
        };
        var launch = new AppBundle.Launch(["/bin/0install", CommandLine.Item], Terminal: false);

        var handler = FileType.GetHandler(fileType, launch, includeMimeTypes: false);
        handler.Launch.Should().Be(launch);
        handler.Description.Should().Be("My type");
        handler.Extensions.Should().Equal("zeroinstalltest");
        handler.ContentTypes.Should().Equal("net.0install.filetype.my-type");
        var exported = handler.ExportedTypes.Should().ContainSingle().Subject;
        exported.Identifier.Should().Be("net.0install.filetype.my-type");
        exported.Extensions.Should().Equal("zeroinstalltest");
        exported.MimeTypes.Should().Equal("application/x-zeroinstall-test");
    }

    [Fact]
    public void UrlProtocolSchemes()
    {
        UrlProtocol.GetSchemes(new() {ID = "myapp"}).Should().Equal("myapp");
        UrlProtocol.GetSchemes(new() {ID = "my app", KnownPrefixes = {new() {Value = "HTTP"}, new() {Value = "my scheme"}, new() {Value = "http"}}}).Should().Equal("http");
    }

    [Fact]
    public void LaunchAgent()
    {
        var agent = DesktopEntry.GetLaunchAgent(new AutoStart {Name = "My App", Command = "daemon"}, _target);
        agent["Label"].Should().Be("net.0install.autostart.My%20App");
        agent.GetStrings("ProgramArguments").Skip(1).Should().Equal("run", "--command", "daemon", "http://example.com/a.xml");
        agent.GetBool("RunAtLoad").Should().BeTrue();
        agent.GetBool("ZeroInstallGenerated").Should().BeTrue();
    }

    [Fact]
    public void IsAliasTo()
    {
        using var tempDir = new TemporaryDirectory("0install-test-alias");
        string aliasPath = Path.Combine(tempDir, "alias");

        static byte[] Item(string value) => [..BitConverter.GetBytes(value.Length), 1, 1, 0, 0, ..Encoding.UTF8.GetBytes(value)];
        File.WriteAllBytes(aliasPath, [..Encoding.ASCII.GetBytes("book\0\0\0\0"), ..Item("Applications"), ..Item("My App.app")]);
        DesktopEntry.IsAliasTo(aliasPath, "/Users/me/Applications/My App.app").Should().BeTrue();
        DesktopEntry.IsAliasTo(aliasPath, "/Users/me/Applications/App.app").Should().BeFalse(because: "only whole path components count");
        DesktopEntry.IsAliasTo(aliasPath, "/Users/me/Applications/Other.app").Should().BeFalse();

        File.WriteAllText(aliasPath, "My App.app");
        DesktopEntry.IsAliasTo(aliasPath, "/Users/me/Applications/My App.app").Should().BeFalse(because: "not a bookmark file");
    }

    [Fact]
    public void QuickActionShellScript()
    {
        var launch = new AppBundle.Launch(["/bin/0install-gui", "run", "http://example.com/a b.xml", "--file=" + CommandLine.Item], Terminal: false);
        ContextMenu.GetShellScript(launch, singleElementOnly: false).Should().Be("""
                                                                                 for f in "$@"; do
                                                                                 	/bin/0install-gui run "http://example.com/a b.xml" --file="$f" >/dev/null 2>&1 &
                                                                                 done

                                                                                 """.Replace("\r\n", "\n"));
        ContextMenu.GetShellScript(launch, singleElementOnly: true).Should().StartWith("f=\"$1\"\n");
    }

    [Fact]
    public void QuickActionShellScriptTerminal()
    {
        var launch = new AppBundle.Launch(["/bin/0install", "run", "http://example.com/a.xml", CommandLine.Item], Terminal: true);
        string script = ContextMenu.GetShellScript(launch, singleElementOnly: false);
        script.Should().Contain("/usr/bin/osascript -e \"on run argv\"");
        script.Should().Contain("-e \"do script \\\"/bin/0install run http://example.com/a.xml \\\" & quoted form of thePath\"");
        script.Should().Contain(" \"$f\"\n");
    }
}
