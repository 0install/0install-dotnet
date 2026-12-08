// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains test methods for <see cref="AppBundle"/>.
/// </summary>
public class AppBundleTest : IDisposable
{
    private static readonly FeedUri _feedUri = new("http://example.com/a.xml");

    private static readonly AppBundle.Launch
        _run = new(["/bin/0install-gui", "run", "http://example.com/a.xml"], Terminal: false),
        _openFile = new(["/bin/0install-gui", "run", "http://example.com/a.xml", CommandLine.Item], Terminal: false),
        _editFile = new(["/bin/0install", "run", "--command", "edit", "http://example.com/a.xml", CommandLine.Item], Terminal: true),
        _openUrl = new(["/bin/0install-gui", "run", "http://example.com/a.xml", "--url=" + CommandLine.Item], Terminal: false);

    private static AppBundle.Claim FileTypeClaim(string id, AppBundle.Launch launch, bool isDefault, params string[] extensions)
        => new($"file-type/{id}", isDefault, Handler: new(launch, $"{id} file", ["net.0install.filetype." + id], extensions, Schemes: [],
            [new("net.0install.filetype." + id, $"{id} file", extensions, ["application/x-" + id])]));

    private static AppBundle.Claim UrlClaim(string scheme)
        => new($"url-protocol/{scheme}", Handler: new(_openUrl, null, ContentTypes: [], Extensions: [], [scheme], ExportedTypes: []));

    private readonly TemporaryDirectory _tempDir = new("0install-test-bundle");
    private string BundlePath => Path.Combine(_tempDir, "My App.app");

    private readonly Dictionary<string, string> _defaultHandlers = new();

    public void Dispose() => _tempDir.Dispose();

    /// <summary>
    /// Opens the test bundle, replacing <c>osacompile</c> with a fake that writes the script as plain text.
    /// </summary>
    private AppBundle OpenBundle()
    {
        var bundle = AppBundle.Open(BundlePath, _feedUri, "My App");
        bundle.RunSystemTools = false;
        bundle.GetDefaultHandler = key => _defaultHandlers.TryGetValue(key, out string? value) ? value : null;
        bundle.SetDefaultHandler = (key, value) => _defaultHandlers[key] = value;
        bundle.Compile = (scriptPath, bundlePath) =>
        {
            string resourcesDir = Path.Combine(bundlePath, "Contents", "Resources");
            Directory.CreateDirectory(resourcesDir);
            File.Copy(scriptPath, Path.Combine(resourcesDir, "script.applescript"));
            File.WriteAllText(Path.Combine(resourcesDir, "Assets.car"), "");
            Directory.CreateDirectory(Path.Combine(bundlePath, "Contents", "MacOS"));
            File.WriteAllText(Path.Combine(bundlePath, "Contents", "MacOS", "applet"), "");
            var info = PropertyList.Dict();
            info["CFBundleExecutable"] = "applet";
            info["CFBundleIconName"] = "applet";
            info["CFBundleName"] = Path.GetFileNameWithoutExtension(bundlePath);
            PropertyList.Save(info, Path.Combine(bundlePath, "Contents", "Info.plist"));
        };
        return bundle;
    }

    private Dictionary<string, object> LoadInfo() => PropertyList.LoadDict(Path.Combine(BundlePath, "Contents", "Info.plist"));

    [Fact]
    public void ToExpression()
    {
        AppBundle.ToExpression(["/bin/0install", "run", "http://example.com/a b.xml", "--file=" + CommandLine.Item, ""], "thePath")
                 .Should().Be(@"""/bin/0install run \""http://example.com/a b.xml\"" --file="" & quoted form of thePath & "" \""\""""");
        AppBundle.ToExpression(["/bin/0install", "run", "uri", CommandLine.Item], variable: null)
                 .Should().Be(@"""/bin/0install run uri""");
    }

    [Fact]
    public void Literal()
        => AppBundle.Literal(@"a""b\c").Should().Be(@"""a\""b\\c""");

    [Theory]
    [InlineData("My App", "My App")]
    [InlineData("A/B:C", "A_B_C")]
    [InlineData(".hidden", "hidden")]
    [InlineData("///", "___")]
    [InlineData("", "App")]
    public void GetFileName(string name, string expected)
        => AppBundle.GetFileName(name).Should().Be(expected);

    [Theory]
    [InlineData(null, "Game", "public.app-category.games")]
    [InlineData(null, "AudioVideo,Video", "public.app-category.video")]
    [InlineData(null, "AudioVideo", "public.app-category.entertainment")]
    [InlineData("Development", "Game", "public.app-category.developer-tools")]
    [InlineData(null, "Unknown", null)]
    public void GetCategory(string? menuCategory, string feedCategories, string? expected)
    {
        var feed = new Feed {Name = "MyApp"};
        feed.Categories.AddRange(feedCategories.Split(',').Select(x => new Category {Name = x}));
        AppBundle.GetCategory(menuCategory, feed).Should().Be(expected);
    }

    [Fact]
    public void Script()
    {
        var bundle = OpenBundle();
        bundle.DefaultLaunch = _run;
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt", "md"));
        bundle.AddClaim(FileTypeClaim("edit", _editFile, isDefault: false, "ed"));
        bundle.AddClaim(UrlClaim("myapp"));

        string script = bundle.GetScript();
        script.Should().Contain("""
                                on run
                                	my runCommand("/bin/0install-gui run http://example.com/a.xml", false)
                                end run
                                """.Replace("\r\n", "\n"));
        script.Should().Contain("""
                                		if thePath ends with ".txt" or thePath ends with ".md" then
                                			my runCommand("/bin/0install-gui run http://example.com/a.xml " & quoted form of thePath, false)
                                		else if thePath ends with ".ed" then
                                			my runCommand("/bin/0install run --command edit http://example.com/a.xml " & quoted form of thePath, true)
                                		else
                                			my runCommand("/bin/0install-gui run http://example.com/a.xml " & quoted form of thePath, false)
                                		end if
                                """.Replace("\r\n", "\n"));
        script.Should().Contain("""
                                	if {"myapp"} contains theScheme then
                                		my runCommand("/bin/0install-gui run http://example.com/a.xml --url=" & quoted form of theURL, false)
                                	end if
                                """.Replace("\r\n", "\n"));
    }

    [Fact]
    public void ScriptWithoutHandlers()
    {
        var bundle = OpenBundle();
        bundle.DefaultLaunch = _run;
        bundle.AddClaim(new("menu-entry//My App", Launch: _run with {Arguments = [.._run.Arguments, "--extra"]}));

        string script = bundle.GetScript();
        script.Should().Contain("\tmy runCommand(\"/bin/0install-gui run http://example.com/a.xml --extra\", false)\n");
        script.Should().Contain("\t\tmy runCommand(\"/bin/0install-gui run http://example.com/a.xml --extra \" & quoted form of thePath, false)\n");
        script.Should().NotContain("theScheme then");
    }

    [Fact]
    public void Info()
    {
        var bundle = OpenBundle();
        bundle.Category = "public.app-category.games";
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt"));
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: true, "txt"));
        bundle.AddClaim(UrlClaim("myapp"));

        var baseInfo = PropertyList.Dict();
        baseInfo["CFBundleExecutable"] = "applet";
        var info = bundle.GetInfo(baseInfo);

        info["CFBundleExecutable"].Should().Be("applet");
        info["CFBundleIdentifier"].Should().Be(bundle.BundleID);
        info["CFBundleName"].Should().Be("My App");
        info["LSApplicationCategoryType"].Should().Be("public.app-category.games");
        info["ZeroInstallFeed"].Should().Be(_feedUri.ToStringRfc());

        var documentType = info.GetDicts("CFBundleDocumentTypes").Should().ContainSingle(because: "claims for the same capability are merged").Subject;
        documentType.GetStrings("LSItemContentTypes").Should().Equal("net.0install.filetype.text");
        documentType["CFBundleTypeRole"].Should().Be("Viewer");

        info.GetDicts("CFBundleURLTypes").Should().ContainSingle()
            .Which.GetStrings("CFBundleURLSchemes").Should().Equal("myapp");

        var exportedType = info.GetDicts("UTExportedTypeDeclarations").Should().ContainSingle().Subject;
        exportedType["UTTypeIdentifier"].Should().Be("net.0install.filetype.text");
        var tags = (Dictionary<string, object>)exportedType["UTTypeTagSpecification"];
        tags.GetStrings("public.filename-extension").Should().Equal("txt");
        tags.GetStrings("public.mime-type").Should().Equal("application/x-text");
    }

    [Fact]
    public void InfoWithoutHandlers()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(new("menu-entry//My App", Launch: _run));

        var info = bundle.GetInfo();
        info.Should().NotContainKey("CFBundleDocumentTypes");
        info.Should().NotContainKey("CFBundleURLTypes");
        info.Should().NotContainKey("UTExportedTypeDeclarations");
        info.Should().NotContainKey("LSApplicationCategoryType");
    }

    [Fact]
    public void ClaimLifecycle()
    {
        var bundle = OpenBundle();
        bundle.DefaultLaunch = _run;
        bundle.AddClaim(new("menu-entry//My App", Launch: _run));
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt"));
        bundle.Save();
        Directory.Exists(BundlePath).Should().BeTrue();
        Directory.GetDirectories(_tempDir).Should().ContainSingle(because: "temporary directories must be cleaned up");

        bundle = OpenBundle();
        bundle.Claims.Select(x => x.ID).Should().Equal("menu-entry//My App", "file-type/text");
        bundle.DefaultLaunch.Should().BeEquivalentTo(_run);
        bundle.Claims[1].Handler!.ExportedTypes.Should().ContainSingle();

        bundle.RemoveClaim("menu-entry//My App", isDefault: false).Should().BeTrue();
        bundle.SaveOrDelete();
        Directory.Exists(BundlePath).Should().BeTrue(because: "the file type still needs the bundle");
        LoadInfo().GetDicts("ZeroInstallClaims").Should().ContainSingle();

        bundle = OpenBundle();
        bundle.RemoveClaim("file-type/text", isDefault: false).Should().BeTrue();
        bundle.SaveOrDelete();
        Directory.Exists(BundlePath).Should().BeFalse();
    }

    [Fact]
    public void RemoveClaimKeepsOtherPurpose()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt"));
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: true, "txt"));

        bundle.RemoveClaim("file-type/text", isDefault: true).Should().BeFalse();
        bundle.Claims.Should().ContainSingle().Which.IsDefault.Should().BeFalse();
    }

    [Fact]
    public void AddClaimReplaces()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt"));
        bundle.AddClaim(FileTypeClaim("text", _editFile, isDefault: false, "txt"));

        bundle.Claims.Should().ContainSingle().Which.Handler!.Launch.Should().Be(_editFile);
    }

    [Fact]
    public void ScriptPrefersDefaultAndSpecificExtensions()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "gz"));
        bundle.AddClaim(FileTypeClaim("edit", _editFile, isDefault: true, "gz"));
        bundle.AddClaim(FileTypeClaim("tar", _openFile, isDefault: false, "tar.gz"));

        string script = bundle.GetScript();
        script.Should().Contain("""
                                		if thePath ends with ".tar.gz" then
                                			my runCommand("/bin/0install-gui run http://example.com/a.xml " & quoted form of thePath, false)
                                		else if thePath ends with ".gz" then
                                			my runCommand("/bin/0install run --command edit http://example.com/a.xml " & quoted form of thePath, true)
                                """.Replace("\r\n", "\n"));
    }

    [Fact]
    public void RestoresPreviousDefaultHandler()
    {
        const string key = "type:net.0install.filetype.text";
        _defaultHandlers[key] = "com.example.other";

        var bundle = OpenBundle();
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: true, "txt"));
        _defaultHandlers[key] = bundle.BundleID;
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: true, "txt")); // Repair
        bundle.Save();

        bundle = OpenBundle();
        bundle.RemoveClaim("file-type/text", isDefault: true);
        _defaultHandlers[key].Should().Be("com.example.other");
    }

    [Fact]
    public void GetPathFindsExistingAndAvoidsCollisions()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(new("menu-entry//My App", Launch: _run));
        bundle.Save();

        AppBundle.GetPath(_tempDir, "Renamed", _feedUri).Should().Be(BundlePath);
        AppBundle.GetPath(_tempDir, "My App", new("http://example.com/b.xml")).Should().Be(Path.Combine(_tempDir, "My App (2).app"));
    }

    [Fact]
    public void Icon()
    {
        string pngPath = Path.Combine(_tempDir, "icon.png");
        File.WriteAllBytes(pngPath, IcnsTest.FakePng(128, 128));
        string iconPath = Path.Combine(BundlePath, "Contents", "Resources", "applet.icns");

        var bundle = OpenBundle();
        bundle.AddClaim(new("menu-entry//My App", Launch: _run));
        bundle.Save(pngPath);
        File.ReadAllBytes(iconPath).Should().Equal(Icns.FromPng(IcnsTest.FakePng(128, 128)));
        File.Exists(Path.Combine(BundlePath, "Contents", "Resources", "Assets.car")).Should().BeFalse();
        var info = LoadInfo();
        info["CFBundleIconFile"].Should().Be("applet");
        info.Should().NotContainKey("CFBundleIconName");

        bundle = OpenBundle();
        bundle.Save(); // Regenerate without feed
        File.ReadAllBytes(iconPath).Should().Equal(Icns.FromPng(IcnsTest.FakePng(128, 128)));
    }

    [Fact]
    public void ForeignBundle()
    {
        Directory.CreateDirectory(Path.Combine(BundlePath, "Contents"));
        var info = PropertyList.Dict();
        info["CFBundleIdentifier"] = "com.example.other";
        PropertyList.Save(info, Path.Combine(BundlePath, "Contents", "Info.plist"));

        FluentActions.Invoking(() => AppBundle.Open(BundlePath, _feedUri, "My App")).Should().Throw<IOException>();
        AppBundle.TryOpenExisting(BundlePath, _feedUri, "My App").Should().BeNull();
        AppBundle.TryOpenExisting(Path.Combine(_tempDir, "Missing.app"), _feedUri, "My App").Should().BeNull();
    }

    [Fact]
    public void OtherFeedBundle()
    {
        var bundle = OpenBundle();
        bundle.AddClaim(new("menu-entry//My App", Launch: _run));
        bundle.Save();

        FluentActions.Invoking(() => AppBundle.Open(BundlePath, new("http://example.com/b.xml"), "My App")).Should().Throw<IOException>();
    }

    [Fact]
    public void RealApplet()
    {
        Assert.SkipUnless(UnixUtils.IsMacOSX, "Requires osacompile");

        var bundle = AppBundle.Open(BundlePath, _feedUri, "My App");
        bundle.RunSystemTools = false; // Do not register the test bundle with Launch Services
        bundle.DefaultLaunch = _run;
        bundle.AddClaim(FileTypeClaim("text", _openFile, isDefault: false, "txt"));
        bundle.AddClaim(UrlClaim("myapp"));
        bundle.Save();

        var info = LoadInfo();
        info["CFBundleIdentifier"].Should().Be(bundle.BundleID);
        string executable = info.GetString("CFBundleExecutable").Should().NotBeNull().And.Subject!;
        string executableDir = Path.Combine(BundlePath, "Contents", "MacOS");
        File.Exists(Path.Combine(executableDir, executable)).Should().BeTrue(
            because: "Contents/MacOS contains: {0}",
            Directory.Exists(executableDir) ? string.Join(", ", Directory.GetFileSystemEntries(executableDir).Select(Path.GetFileName)) : "(missing)");
    }
}
