// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Collections;
using System.Text;
using NanoByte.Common.Native;
using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// A generated macOS app bundle that launches a Zero Install application. There is at most one per application.
/// </summary>
internal sealed class AppBundle
{
    #region Constants
    private const string
        FeedKey = "ZeroInstallFeed",
        ClaimsKey = "ZeroInstallClaims",
        DefaultLaunchKey = "ZeroInstallDefaultLaunch",
        CustomIconKey = "ZeroInstallCustomIcon",
        CategoryKey = "LSApplicationCategoryType",
        IconName = "applet";

    private const string PlaceholderItem = "thePath", PlaceholderUrl = "theURL";
    #endregion

    #region Data model
    /// <summary>
    /// A command-line for launching the application.
    /// </summary>
    /// <param name="Arguments">The executable and its arguments. May contain <see cref="CommandLine.Item"/> as a placeholder for a file or URL.</param>
    /// <param name="Terminal">Run the command in a terminal window.</param>
    public sealed record Launch(IReadOnlyList<string> Arguments, bool Terminal)
    {
        public Dictionary<string, object> ToDict()
        {
            var dict = PropertyList.Dict();
            dict["Arguments"] = Arguments.ToList();
            dict["Terminal"] = Terminal;
            return dict;
        }

        public static Launch FromDict(IDictionary<string, object> dict)
            => new(dict.GetStrings("Arguments"), dict.GetBool("Terminal"));
    }

    /// <summary>
    /// A file type with an extension the system does not know yet.
    /// </summary>
    /// <param name="Identifier">The Uniform Type Identifier to declare.</param>
    /// <param name="Description">A human-readable description; can be <c>null</c>.</param>
    /// <param name="Extensions">The file extensions without leading dots.</param>
    /// <param name="MimeTypes">The MIME types.</param>
    public sealed record ExportedType(string Identifier, string? Description, IReadOnlyList<string> Extensions, IReadOnlyList<string> MimeTypes)
    {
        public Dictionary<string, object> ToDict()
        {
            var dict = PropertyList.Dict();
            dict["Identifier"] = Identifier;
            if (Description != null) dict["Description"] = Description;
            dict["Extensions"] = Extensions.ToList();
            dict["MimeTypes"] = MimeTypes.ToList();
            return dict;
        }

        public static ExportedType FromDict(IDictionary<string, object> dict)
            => new(dict.GetString("Identifier") ?? "", dict.GetString("Description"), dict.GetStrings("Extensions"), dict.GetStrings("MimeTypes"));
    }

    /// <summary>
    /// Describes how the application handles files or URLs.
    /// </summary>
    /// <param name="Launch">The command-line to run, with <see cref="CommandLine.Item"/> in place of the file or URL.</param>
    /// <param name="Description">A human-readable description of the handled type; can be <c>null</c>.</param>
    /// <param name="ContentTypes">The Uniform Type Identifiers of the file types handled.</param>
    /// <param name="Extensions">The file extensions handled, without leading dots. Used to choose between multiple handlers.</param>
    /// <param name="Schemes">The URL schemes handled.</param>
    /// <param name="ExportedTypes">File types to declare, because the system does not know them yet.</param>
    public sealed record Handler(Launch Launch, string? Description, IReadOnlyList<string> ContentTypes, IReadOnlyList<string> Extensions, IReadOnlyList<string> Schemes, IReadOnlyList<ExportedType> ExportedTypes)
    {
        public Dictionary<string, object> ToDict()
        {
            var dict = PropertyList.Dict();
            dict["Launch"] = Launch.ToDict();
            if (Description != null) dict["Description"] = Description;
            dict["ContentTypes"] = ContentTypes.ToList();
            dict["Extensions"] = Extensions.ToList();
            dict["Schemes"] = Schemes.ToList();
            dict["ExportedTypes"] = ExportedTypes.Select(x => (object)x.ToDict()).ToList();
            return dict;
        }

        public static Handler FromDict(IDictionary<string, object> dict)
            => new(
                dict.TryGetValue("Launch", out var launch) && launch is IDictionary<string, object> launchDict ? Launch.FromDict(launchDict) : new([], false),
                dict.GetString("Description"),
                dict.GetStrings("ContentTypes"),
                dict.GetStrings("Extensions"),
                dict.GetStrings("Schemes"),
                dict.GetDicts("ExportedTypes").Select(ExportedType.FromDict).ToList());
    }

    /// <summary>
    /// Records that an access point or capability uses the bundle.
    /// </summary>
    /// <param name="ID">Identifies the access point or capability within the application, e.g. <c>menu-entry/Name</c> or <c>file-type/ID</c>.</param>
    /// <param name="IsDefault"><c>true</c> if the application is the default handler; <c>false</c> if it is just one of the possible handlers.</param>
    /// <param name="Launch">The command-line to use when the bundle is opened directly; can be <c>null</c>.</param>
    /// <param name="Handler">How files or URLs are handled; can be <c>null</c>.</param>
    public sealed record Claim(string ID, bool IsDefault = false, Launch? Launch = null, Handler? Handler = null)
    {
        /// <summary>
        /// The bundle identifiers of the default handlers that were replaced, by <see cref="DefaultHandlerKeys"/>.
        /// </summary>
        public Dictionary<string, string> PreviousHandlers { get; init; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Identifies the URL schemes and content types of the <see cref="Handler"/>, e.g. <c>scheme:mailto</c> or <c>type:public.html</c>.
        /// </summary>
        public IEnumerable<string> DefaultHandlerKeys
            => Handler == null
                ? []
                : Handler.Schemes.Select(x => "scheme:" + x).Concat(Handler.ContentTypes.Select(x => "type:" + x));

        public Dictionary<string, object> ToDict()
        {
            var dict = PropertyList.Dict();
            dict["ID"] = ID;
            dict["Default"] = IsDefault;
            if (Launch != null) dict["Launch"] = Launch.ToDict();
            if (Handler != null) dict["Handler"] = Handler.ToDict();
            if (PreviousHandlers.Count != 0) dict["PreviousHandlers"] = PreviousHandlers.ToDictionary(x => x.Key, x => (object)x.Value);
            return dict;
        }

        public static Claim FromDict(IDictionary<string, object> dict)
            => new(
                dict.GetString("ID") ?? "",
                dict.GetBool("Default"),
                dict.TryGetValue("Launch", out var launch) && launch is IDictionary<string, object> launchDict ? Launch.FromDict(launchDict) : null,
                dict.TryGetValue("Handler", out var handler) && handler is IDictionary<string, object> handlerDict ? Handler.FromDict(handlerDict) : null)
            {
                PreviousHandlers = dict.TryGetValue("PreviousHandlers", out var previous) && previous is IDictionary<string, object> previousDict
                    ? previousDict.Keys.ToDictionary(x => x, x => previousDict.GetString(x) ?? "", StringComparer.Ordinal)
                    : new(StringComparer.Ordinal)
            };
    }
    #endregion

    #region Properties
    /// <summary>
    /// The path of the <c>.app</c> directory.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The URI of the feed of the application.
    /// </summary>
    public FeedUri FeedUri { get; }

    /// <summary>
    /// The name of the application.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// The App Store category of the application, e.g. <c>public.app-category.games</c>; can be <c>null</c>.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>
    /// The command-line to use when the bundle is opened directly and no claim specifies one.
    /// </summary>
    public Launch? DefaultLaunch { get; set; }

    /// <summary>
    /// The access points and capabilities using the bundle.
    /// </summary>
    public List<Claim> Claims { get; } = [];

    /// <summary>
    /// Indicates whether the bundle currently contains an icon from the feed.
    /// </summary>
    public bool HasCustomIcon { get; private set; }

    /// <summary>
    /// Indicates whether the bundle exists on disk.
    /// </summary>
    public bool Exists => Directory.Exists(Path);

    /// <summary>
    /// The identifier of the bundle.
    /// </summary>
    public string BundleID => GetBundleID(FeedUri);

    /// <summary>
    /// Compiles an AppleScript file (first argument) into an app bundle (second argument).
    /// </summary>
    internal Action<string, string> Compile { get; set; } = (scriptPath, bundlePath)
        => new ProcessLauncher("/usr/bin/osacompile").RunAndCapture("-o", bundlePath, scriptPath);

    /// <summary>
    /// Run <c>codesign</c> and <c>lsregister</c> after changing the bundle.
    /// </summary>
    internal bool RunSystemTools { get; set; } = UnixUtils.IsMacOSX;

    /// <summary>
    /// Returns the bundle identifier of the default handler for one of the <see cref="Claim.DefaultHandlerKeys"/>.
    /// </summary>
    internal Func<string, string?> GetDefaultHandler { get; set; } = LaunchServices.GetDefaultHandler;

    /// <summary>
    /// Sets the default handler (second argument is a bundle identifier) for one of the <see cref="Claim.DefaultHandlerKeys"/>.
    /// </summary>
    internal Action<string, string> SetDefaultHandler { get; set; } = LaunchServices.SetDefaultHandler;
    #endregion

    private AppBundle(string path, FeedUri feedUri, string name)
    {
        Path = path;
        FeedUri = feedUri;
        Name = name;
    }

    #region Static helpers
    /// <summary>
    /// Returns the path of the existing app bundle for an application, or the path to create a new one at.
    /// </summary>
    public static string GetPath(AppEntry appEntry, bool machineWide)
        => GetPath(
            machineWide ? "/Applications" : Paths.Combine(Locations.HomeDir, "Applications"),
            appEntry.Name,
            appEntry.InterfaceUri);

    /// <summary>
    /// Returns the path of the existing app bundle for an application, or the path to create a new one at.
    /// </summary>
    /// <param name="applicationsDir">The directory containing app bundles.</param>
    /// <param name="name">The current name of the application. An existing bundle may use an older name.</param>
    /// <param name="feedUri">The URI of the feed of the application.</param>
    internal static string GetPath(string applicationsDir, string name, FeedUri feedUri)
    {
        string feed = feedUri.ToStringRfc();
        string fileName = GetFileName(name);
        string path = Paths.Combine(applicationsDir, fileName + ".app");
        if (TryGetFeed(path) == feed) return path;

        if (Directory.Exists(applicationsDir))
        {
            // Hidden directories are temporary copies
            var existing = Directory.GetDirectories(applicationsDir, "*.app")
                                    .Where(x => !System.IO.Path.GetFileName(x)!.StartsWithOrdinal("."))
                                    .FirstOrDefault(x => TryGetFeed(x) == feed);
            if (existing != null) return existing;
        }

        // Avoid collisions with other applications of the same name
        for (int i = 2; TryGetFeed(path) != null; i++)
            path = Paths.Combine(applicationsDir, $"{fileName} ({i}).app");
        return path;
    }

    private static string? TryGetFeed(string bundlePath)
    {
        try
        {
            return TryLoadInfo(bundlePath)?.GetString(FeedKey);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            Log.Debug($"Unable to read app bundle {bundlePath}", ex);
            return null;
        }
    }

    /// <summary>
    /// Converts an application name to a safe file name.
    /// </summary>
    internal static string GetFileName(string name)
    {
        string fileName = new string(name.Select(c => SafeName.IsInvalidChar(c) ? '_' : c).ToArray()).Trim().TrimStart('.', '-');
        return fileName.Length == 0 ? "App" : fileName;
    }

    /// <summary>
    /// Returns the bundle identifier for an application.
    /// </summary>
    public static string GetBundleID(FeedUri feedUri)
        => $"net.0install.app.{feedUri.ToStringRfc().HashSha256()[..16].ToLowerInvariant()}";

    /// <summary>
    /// Opens the app bundle for an application, or prepares a new one if it does not exist yet.
    /// </summary>
    /// <param name="path">The path of the <c>.app</c> directory.</param>
    /// <param name="feedUri">The URI of the feed of the application.</param>
    /// <param name="name">The name of the application.</param>
    /// <exception cref="IOException">The path is used by something not generated by Zero Install for this application.</exception>
    public static AppBundle Open(string path, FeedUri feedUri, string name)
    {
        var bundle = new AppBundle(path, feedUri, name);
        if (File.Exists(path)) throw new IOException(string.Format(Resources.AliasFileNotOwned, path));
        if (!Directory.Exists(path)) return bundle;

        var info = TryLoadInfo(path);
        if (info == null || info.GetString(FeedKey) != feedUri.ToStringRfc()) throw new IOException(string.Format(Resources.AliasFileNotOwned, path));

        bundle.Category = info.GetString(CategoryKey);
        bundle.HasCustomIcon = info.GetBool(CustomIconKey);
        if (info.TryGetValue(DefaultLaunchKey, out var defaultLaunch) && defaultLaunch is IDictionary<string, object> defaultLaunchDict)
            bundle.DefaultLaunch = Launch.FromDict(defaultLaunchDict);
        bundle.Claims.AddRange(info.GetDicts(ClaimsKey).Select(Claim.FromDict).Where(x => x.ID.Length != 0));
        return bundle;
    }

    /// <summary>
    /// Opens the existing app bundle for an application.
    /// </summary>
    /// <returns>The bundle; <c>null</c> if it does not exist or was not generated by Zero Install for this application.</returns>
    public static AppBundle? TryOpenExisting(string path, FeedUri feedUri, string name)
    {
        if (!Directory.Exists(path)) return null;

        try
        {
            return Open(path, feedUri, name);
        }
        catch (IOException ex)
        {
            Log.Warn(ex.Message, ex);
            return null;
        }
    }

    private static Dictionary<string, object>? TryLoadInfo(string bundlePath)
    {
        string infoPath = GetInfoPath(bundlePath);
        if (!File.Exists(infoPath)) return null;

        try
        {
            return PropertyList.LoadDict(infoPath);
        }
        catch (InvalidDataException ex)
        {
            Log.Debug($"Unable to parse {infoPath}", ex);
            return null;
        }
    }

    private static string GetInfoPath(string bundlePath) => Paths.Combine(bundlePath, "Contents", "Info.plist");
    #endregion

    #region Integration
    /// <summary>
    /// Adds a claim to the app bundle of an application, creating the bundle if necessary.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="claim">The claim to add.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="machineWide">Use the machine-wide bundle instead of the one for the current user.</param>
    /// <param name="menuCategory">The category/folder chosen for a menu entry; can be <c>null</c>.</param>
    /// <returns>The saved bundle.</returns>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static AppBundle Add(AppEntry appEntry, FeedTarget target, Claim claim, IIconStore iconStore, bool machineWide, string? menuCategory = null)
    {
        // Get icon before making any changes, because downloads may fail
        string? iconPath = Icns.GetIconPath(target, command: null, iconStore);

        var bundle = Open(GetPath(appEntry, machineWide), appEntry.InterfaceUri, appEntry.Name);
        bundle.Name = appEntry.Name;
        bundle.Category = GetCategory(menuCategory, target.Feed) ?? bundle.Category;
        bundle.DefaultLaunch = GetLaunch(target, command: null);
        bundle.AddClaim(claim);
        bundle.Save(iconPath);

        // Launch Services only accepts registered bundles as default handlers
        if (claim.IsDefault)
        {
            foreach (string key in claim.DefaultHandlerKeys)
                bundle.SetDefaultHandler(key, bundle.BundleID);
        }

        return bundle;
    }

    /// <summary>
    /// Removes a claim from the app bundle of an application, deleting the bundle if it was the last one.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="id">The <see cref="Claim.ID"/>.</param>
    /// <param name="isDefault">The <see cref="Claim.IsDefault"/>.</param>
    /// <param name="machineWide">Use the machine-wide bundle instead of the one for the current user.</param>
    /// <returns><c>true</c> if there is no longer any claim with the <paramref name="id"/>; <c>false</c> if there is still one with the opposite value for <paramref name="isDefault"/>.</returns>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static bool Remove(AppEntry appEntry, string id, bool isDefault, bool machineWide)
    {
        if (TryOpenExisting(GetPath(appEntry, machineWide), appEntry.InterfaceUri, appEntry.Name) is not {} bundle) return true;

        bool removed = bundle.RemoveClaim(id, isDefault);
        bundle.SaveOrDelete();
        return removed;
    }

    /// <summary>
    /// Returns the command-line for running a command of an application.
    /// </summary>
    public static Launch GetLaunch(FeedTarget target, string? command)
    {
        bool terminal = FreeDesktop.NeedsTerminal(target, command);
        return new(CommandLine.GetRunArguments(target.Uri, target.GetExplicitCommand(command)).Prepend(CommandLine.GetLauncher(gui: !terminal)).ToList(), terminal);
    }

    /// <summary>
    /// Returns the command-line for running a verb of an application, with <see cref="CommandLine.Item"/> in place of the file or URL.
    /// </summary>
    public static Launch GetLaunch(FeedTarget target, Verb verb)
    {
        bool terminal = FreeDesktop.NeedsTerminal(target, verb.Command);
        return new(CommandLine.GetRunArguments(target, verb).Prepend(CommandLine.GetLauncher(gui: !terminal)).ToList(), terminal);
    }

    /// <summary>
    /// Determines the App Store category of an application.
    /// </summary>
    /// <param name="menuCategory">The category/folder chosen for the menu entry; can be <c>null</c>.</param>
    /// <param name="feed">The feed of the application.</param>
    /// <returns>The category; <c>null</c> if there is no matching one.</returns>
    internal static string? GetCategory(string? menuCategory, Feed feed)
        => FreeDesktop.GetCategories(menuCategory, feed)
                      .Select(x => x switch
                       {
                           "Audio" => "public.app-category.music",
                           "Video" => "public.app-category.video",
                           "Development" => "public.app-category.developer-tools",
                           "Education" or "Science" => "public.app-category.education",
                           "Game" => "public.app-category.games",
                           "Graphics" => "public.app-category.graphics-design",
                           "Network" => "public.app-category.social-networking",
                           "Office" => "public.app-category.productivity",
                           "Settings" or "System" or "Utility" => "public.app-category.utilities",
                           _ => null
                       })
                      .FirstOrDefault(x => x != null)
        ?? (FreeDesktop.GetCategories(menuCategory, feed).Contains("AudioVideo") ? "public.app-category.entertainment" : null);
    #endregion

    #region Claims
    /// <summary>
    /// Adds a claim, replacing any existing claim with the same <see cref="Claim.ID"/> and <see cref="Claim.IsDefault"/>.
    /// </summary>
    public void AddClaim(Claim claim)
    {
        if (claim.IsDefault) claim = claim with {PreviousHandlers = GetPreviousHandlers(claim)};
        Claims.RemoveAll(x => x.ID == claim.ID && x.IsDefault == claim.IsDefault);

        if (claim.Launch != null && GetLaunchClaim() is {Launch: {} existing} && !existing.Arguments.SequenceEqual(claim.Launch.Arguments))
            Log.Info($"'{Name}' already launches '{string.Join(" ", existing.Arguments)}' when opened directly, ignoring '{string.Join(" ", claim.Launch.Arguments)}'");

        Claims.Add(claim);
    }

    private Dictionary<string, string> GetPreviousHandlers(Claim claim)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in claim.DefaultHandlerKeys)
        {
            if (GetDefaultHandler(key) is {} current && !IsOwnID(current))
                result[key] = current;
            else
            {
                // Already the default handler, so keep what was recorded back then
                var recorded = Claims.FirstOrDefault(x => x.PreviousHandlers.ContainsKey(key));
                if (recorded != null) result[key] = recorded.PreviousHandlers[key];
            }
        }
        return result;
    }

    private bool IsOwnID(string bundleID) => string.Equals(bundleID, BundleID, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Removes a claim, restoring any default handlers it replaced.
    /// </summary>
    /// <returns><c>true</c> if there is no longer any claim with the <paramref name="id"/>; <c>false</c> if there is still one with the opposite value for <paramref name="isDefault"/>.</returns>
    public bool RemoveClaim(string id, bool isDefault)
    {
        var removed = Claims.Where(x => x.ID == id && x.IsDefault == isDefault).ToList();
        Claims.RemoveAll(removed.Contains);
        foreach (var pair in removed.SelectMany(x => x.PreviousHandlers))
        {
            if (Claims.FirstOrDefault(x => x.IsDefault && x.DefaultHandlerKeys.Contains(pair.Key)) is {} heir)
            {
                if (!heir.PreviousHandlers.ContainsKey(pair.Key)) heir.PreviousHandlers.Add(pair.Key, pair.Value);
            }
            else if (GetDefaultHandler(pair.Key) is {} current && IsOwnID(current))
                SetDefaultHandler(pair.Key, pair.Value);
        }
        return Claims.All(x => x.ID != id);
    }

    private Claim? GetLaunchClaim() => Claims.FirstOrDefault(x => x.Launch != null);

    /// <summary>
    /// The command-line to use when the bundle is opened directly.
    /// </summary>
    public Launch? EffectiveLaunch => GetLaunchClaim()?.Launch ?? DefaultLaunch;

    /// <summary>
    /// The file and URL handlers, with one entry per capability. Default handlers come first.
    /// </summary>
    private IEnumerable<(string id, Handler handler)> GetHandlers()
        => Claims.Where(x => x.Handler != null)
                 .GroupBy(x => x.ID)
                 .OrderByDescending(x => x.Any(claim => claim.IsDefault))
                 .Select(group =>
                  {
                      var handlers = group.OrderByDescending(x => x.IsDefault).Select(x => x.Handler!).ToList();
                      return (group.Key, handlers[0] with
                      {
                          ContentTypes = handlers.SelectMany(x => x.ContentTypes).Distinct().ToList(),
                          Extensions = handlers.SelectMany(x => x.Extensions).Distinct().ToList(),
                          Schemes = handlers.SelectMany(x => x.Schemes).Distinct().ToList(),
                          ExportedTypes = handlers.SelectMany(x => x.ExportedTypes).ToList()
                      });
                  });
    #endregion

    #region AppleScript
    /// <summary>
    /// Generates the AppleScript source for the applet.
    /// </summary>
    public string GetScript()
    {
        var handlers = GetHandlers().Select(x => x.handler).ToList();
        var fileHandlers = handlers.Where(x => x.ContentTypes.Count != 0 || x.Extensions.Count != 0).ToList();
        var urlHandlers = handlers.Where(x => x.Schemes.Count != 0).ToList();

        var builder = new StringBuilder();
        void Line(string line = "") => builder.Append(line).Append('\n');

        Line("on run");
        if (EffectiveLaunch is {} launch) Line($"\tmy runCommand({ToExpression(launch.Arguments, null)}, {Bool(launch.Terminal)})");
        Line("end run");
        Line();

        Line("on open theItems");
        Line("\trepeat with theItem in theItems");
        Line($"\t\tset {PlaceholderItem} to POSIX path of theItem");
        bool first = true;
        // More specific extensions (e.g. "tar.gz") must be checked before less specific ones (e.g. "gz")
        var branches = fileHandlers.SelectMany((handler, index) => handler.Extensions.Select(extension => (handler, index, extension)))
                                   .GroupBy(x => x.extension, StringComparer.OrdinalIgnoreCase)
                                   .Select(x => x.First())
                                   .GroupBy(x => (dots: x.extension.Count(c => c == '.'), x.index))
                                   .OrderByDescending(x => x.Key.dots);
        foreach (var branch in branches)
        {
            var handler = branch.First().handler;
            string condition = string.Join(" or ", branch.Select(x => $"{PlaceholderItem} ends with {Literal("." + x.extension)}"));
            Line($"\t\t{(first ? "if" : "else if")} {condition} then");
            Line($"\t\t\tmy runCommand({ToExpression(handler.Launch.Arguments, PlaceholderItem)}, {Bool(handler.Launch.Terminal)})");
            first = false;
        }
        if (!first) Line("\t\telse");
        string indent = first ? "\t\t" : "\t\t\t";
        if (fileHandlers.FirstOrDefault() is {} fallback)
            Line($"{indent}my runCommand({ToExpression(fallback.Launch.Arguments, PlaceholderItem)}, {Bool(fallback.Launch.Terminal)})");
        else if (EffectiveLaunch is {} launchWithFile)
            Line($"{indent}my runCommand({ToExpression([..launchWithFile.Arguments, CommandLine.Item], PlaceholderItem)}, {Bool(launchWithFile.Terminal)})");
        if (!first) Line("\t\tend if");
        Line("\tend repeat");
        Line("end open");
        Line();

        Line($"on open location {PlaceholderUrl}");
        Line($"\tset theScheme to my schemeOf({PlaceholderUrl})");
        first = true;
        foreach (var handler in urlHandlers)
        {
            Line($"\t{(first ? "if" : "else if")} {{{string.Join(", ", handler.Schemes.Select(Literal))}}} contains theScheme then");
            Line($"\t\tmy runCommand({ToExpression(handler.Launch.Arguments, PlaceholderUrl)}, {Bool(handler.Launch.Terminal)})");
            first = false;
        }
        if (!first) Line("\tend if");
        Line("end open location");
        Line();

        Line("on runCommand(theCommand, inTerminal)");
        Line("\tif inTerminal then");
        Line("\t\ttell application \"Terminal\"");
        Line("\t\t\tactivate");
        Line("\t\t\tdo script theCommand");
        Line("\t\tend tell");
        Line("\telse");
        Line("\t\tdo shell script theCommand & \" >/dev/null 2>&1 &\"");
        Line("\tend if");
        Line("end runCommand");
        Line();

        Line("on schemeOf(theURL)");
        Line("\tset AppleScript's text item delimiters to \":\"");
        Line("\tset theScheme to first text item of theURL");
        Line("\tset AppleScript's text item delimiters to \"\"");
        Line("\treturn theScheme");
        Line("end schemeOf");

        return builder.ToString();

        static string Bool(bool value) => value ? "true" : "false";
    }

    /// <summary>
    /// Generates an AppleScript expression that evaluates to a shell command-line.
    /// </summary>
    /// <param name="arguments">The executable and its arguments.</param>
    /// <param name="variable">The AppleScript variable to insert in place of <see cref="CommandLine.Item"/>; <c>null</c> to remove arguments containing it.</param>
    internal static string ToExpression(IEnumerable<string> arguments, string? variable)
    {
        var segments = new List<string>();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length != 0) segments.Add(Literal(literal.ToString()));
            literal.Clear();
        }

        bool firstArgument = true;
        foreach (string argument in arguments)
        {
            string[] parts = argument.Split([CommandLine.Item], StringSplitOptions.None);
            if (parts.Length > 1 && variable == null) continue;

            if (!firstArgument) literal.Append(' ');
            firstArgument = false;
            if (argument.Length == 0) literal.Append("\"\"");

            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    Flush();
                    segments.Add($"quoted form of {variable}");
                }
                if (parts[i].Length != 0) literal.Append(parts[i].EscapeArgumentPosix());
            }
        }
        Flush();

        return segments.Count == 0 ? "\"\"" : string.Join(" & ", segments);
    }

    /// <summary>
    /// Escapes a string as an AppleScript string literal.
    /// </summary>
    internal static string Literal(string value)
        => "\"" + value.Replace(@"\", @"\\").Replace("\"", "\\\"") + "\"";
    #endregion

    #region Info.plist
    /// <summary>
    /// Generates the contents of <c>Info.plist</c>.
    /// </summary>
    /// <param name="baseInfo">The <c>Info.plist</c> generated by <c>osacompile</c> to extend.</param>
    public Dictionary<string, object> GetInfo(IDictionary<string, object>? baseInfo = null)
    {
        var info = PropertyList.Dict();
        if (baseInfo != null)
        {
            foreach (var pair in baseInfo)
                info[pair.Key] = pair.Value;
        }

        info["CFBundleIdentifier"] = BundleID;
        info["CFBundleName"] = Name;
        info["CFBundleDisplayName"] = Name;
        info["LSUIElement"] = true; // The applet only launches the actual application, so it should not show up in the Dock
        Set(CategoryKey, Category);

        if (HasCustomIcon)
        {
            info["CFBundleIconFile"] = IconName;
            info.Remove("CFBundleIconName"); // Would take precedence over CFBundleIconFile
        }

        var handlers = GetHandlers().ToList();
        Set("CFBundleDocumentTypes", handlers
                                    .Where(x => x.handler.ContentTypes.Count != 0)
                                    .Select(x =>
                                     {
                                         var type = PropertyList.Dict();
                                         type["CFBundleTypeName"] = x.handler.Description ?? x.id;
                                         type["CFBundleTypeRole"] = "Viewer";
                                         type["LSHandlerRank"] = "Default";
                                         type["LSItemContentTypes"] = x.handler.ContentTypes.ToList();
                                         return (object)type;
                                     }).ToList());
        Set("CFBundleURLTypes", handlers
                               .Where(x => x.handler.Schemes.Count != 0)
                               .Select(x =>
                                {
                                    var type = PropertyList.Dict();
                                    type["CFBundleURLName"] = x.handler.Description ?? x.id;
                                    type["CFBundleURLSchemes"] = x.handler.Schemes.ToList();
                                    return (object)type;
                                }).ToList());
        Set("UTExportedTypeDeclarations", handlers
                                         .SelectMany(x => x.handler.ExportedTypes)
                                         .GroupBy(x => x.Identifier)
                                         .Select(x =>
                                          {
                                              var exported = x.First();
                                              var tags = PropertyList.Dict();
                                              tags["public.filename-extension"] = exported.Extensions.ToList();
                                              if (exported.MimeTypes.Count != 0) tags["public.mime-type"] = exported.MimeTypes.ToList();
                                              var type = PropertyList.Dict();
                                              type["UTTypeIdentifier"] = exported.Identifier;
                                              if (exported.Description != null) type["UTTypeDescription"] = exported.Description;
                                              type["UTTypeConformsTo"] = new List<string> {"public.data"};
                                              type["UTTypeTagSpecification"] = tags;
                                              return (object)type;
                                          }).ToList());

        info[FeedKey] = FeedUri.ToStringRfc();
        info[CustomIconKey] = HasCustomIcon;
        if (DefaultLaunch == null) info.Remove(DefaultLaunchKey);
        else info[DefaultLaunchKey] = DefaultLaunch.ToDict();
        info[ClaimsKey] = Claims.Select(x => (object)x.ToDict()).ToList();

        return info;

        void Set(string key, object? value)
        {
            if (value is null or ICollection {Count: 0}) info.Remove(key);
            else info[key] = value;
        }
    }
    #endregion

    #region Save
    /// <summary>
    /// Writes the bundle to disk, replacing any previous version, and registers it with Launch Services.
    /// </summary>
    /// <param name="iconPath">The path of an ICNS or PNG file to use as the icon; <c>null</c> to keep the existing icon.</param>
    /// <exception cref="IOException">A problem occurred while creating the bundle.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public void Save(string? iconPath = null)
    {
        string parentDir = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(parentDir);
        string tempPath = Paths.Combine(parentDir, $".{System.IO.Path.GetFileNameWithoutExtension(Path)}.{Guid.NewGuid():N}.app");

        try
        {
            using (var tempDir = new TemporaryDirectory("0install-applet"))
            {
                string scriptPath = System.IO.Path.Combine(tempDir, "applet.applescript");
                File.WriteAllText(scriptPath, GetScript(), Encoding.Unicode); // osacompile only detects Unicode with a BOM
                Log.Debug($"Compiling applet: {Path}");
                try
                {
                    Compile(scriptPath, tempPath);
                }
                catch (ExitCodeException ex)
                {
                    throw new IOException($"Failed to compile applet for {Path}", ex);
                }
            }

            WriteIcon(tempPath, iconPath);

            string infoPath = GetInfoPath(tempPath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(infoPath)!);
            PropertyList.Save(GetInfo(GetCompiledInfo(tempPath)), infoPath);

            // Changing Info.plist invalidates the ad-hoc signature of the applet, which Apple Silicon Macs require
            if (RunSystemTools) FreeDesktop.TryRun("/usr/bin/codesign", ["--force", "--sign", "-", tempPath]);

            Replace(tempPath, Path);
        }
        finally
        {
            if (Directory.Exists(tempPath)) Directory.Delete(tempPath, recursive: true);
        }

        if (RunSystemTools) LaunchServices.Register(Path);
    }

    /// <summary>
    /// Reads the <c>Info.plist</c> generated by <see cref="Compile"/> and makes sure it points to the applet's executable.
    /// </summary>
    /// <exception cref="IOException">The compiled bundle does not contain an executable.</exception>
    private static Dictionary<string, object> GetCompiledInfo(string bundlePath)
    {
        // osacompile may write binary property lists, which PropertyList cannot parse
        string infoPath = GetInfoPath(bundlePath);
        if (UnixUtils.IsMacOSX && File.Exists(infoPath))
            FreeDesktop.TryRun("/usr/bin/plutil", ["-convert", "xml1", infoPath]);

        var info = TryLoadInfo(bundlePath) ?? PropertyList.Dict();

        string executableDir = Paths.Combine(bundlePath, "Contents", "MacOS");
        string[] executables = Directory.Exists(executableDir)
            ? Directory.GetFiles(executableDir).Select(x => System.IO.Path.GetFileName(x) ?? "").ToArray()
            : [];
        if (info.GetString("CFBundleExecutable") is {} executable && executables.Contains(executable)) return info;

        if (executables.Length == 0)
            throw new IOException($"Compiling the applet did not produce an executable in {executableDir}");
        info["CFBundleExecutable"] = executables[0];
        return info;
    }

    private void WriteIcon(string bundlePath, string? iconPath)
    {
        string resourcesDir = Paths.Combine(bundlePath, "Contents", "Resources");
        Directory.CreateDirectory(resourcesDir);
        string targetPath = Paths.Combine(resourcesDir, IconName + ".icns");

        string? previousIconPath = HasCustomIcon ? Paths.Combine(Path, "Contents", "Resources", IconName + ".icns") : null;
        try
        {
            if (iconPath != null) Icns.Write(iconPath, targetPath);
            else if (previousIconPath != null && File.Exists(previousIconPath)) File.Copy(previousIconPath, targetPath, overwrite: true);
            else return;
        }
        catch (InvalidDataException ex)
        {
            Log.Warn($"Unable to use icon {iconPath}", ex);
            return;
        }

        HasCustomIcon = true;
        string assetsPath = Paths.Combine(resourcesDir, "Assets.car"); // Contains the default applet icon on newer versions of macOS
        if (File.Exists(assetsPath)) File.Delete(assetsPath);
    }

    /// <summary>
    /// Replaces a directory with another one with minimal downtime.
    /// </summary>
    private static void Replace(string sourcePath, string targetPath)
    {
        if (!Directory.Exists(targetPath))
        {
            Directory.Move(sourcePath, targetPath);
            return;
        }

        string backupPath = sourcePath + ".old";
        Directory.Move(targetPath, backupPath);
        try
        {
            Directory.Move(sourcePath, targetPath);
        }
        catch
        {
            Directory.Move(backupPath, targetPath);
            throw;
        }
        Directory.Delete(backupPath, recursive: true);
    }

    /// <summary>
    /// Unregisters the bundle from Launch Services and deletes it.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while deleting the bundle.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public void Delete()
    {
        if (!Exists) return;

        if (RunSystemTools) LaunchServices.Unregister(Path);
        Log.Debug($"Deleting app bundle: {Path}");
        Directory.Delete(Path, recursive: true);
    }

    /// <summary>
    /// Saves the bundle if it has any claims left; deletes it otherwise.
    /// </summary>
    public void SaveOrDelete()
    {
        if (Claims.Count == 0) Delete();
        else Save();
    }
    #endregion
}
