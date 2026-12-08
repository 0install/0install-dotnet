// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains control logic for applying <see cref="Model.Capabilities.ContextMenu"/> and <see cref="AccessPoints.ContextMenu"/> on macOS systems.
/// </summary>
/// <remarks>Each verb becomes a Quick Action (an Automator workflow in the Services directory), which Finder shows in its context menu.</remarks>
public static class ContextMenu
{
    private const string Marker = "ZeroInstallGenerated";

    #region Apply
    /// <summary>
    /// Adds a context menu entry to the current system.
    /// </summary>
    /// <param name="target">The application being integrated.</param>
    /// <param name="contextMenu">The context menu entry to add.</param>
    /// <param name="machineWide">Add the context menu entry machine-wide instead of just for the current user.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Apply(FeedTarget target, Model.Capabilities.ContextMenu contextMenu, IIconStore iconStore, bool machineWide)
    {
        #region Sanity checks
        if (contextMenu == null) throw new ArgumentNullException(nameof(contextMenu));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        var fileTypes = GetFileTypes(contextMenu);
        foreach (var verb in contextMenu.Verbs)
        {
            string path = GetPath(contextMenu, verb, machineWide);
            if (File.Exists(path) || Directory.Exists(path) && !IsGenerated(path))
                throw new IOException(string.Format(Resources.AliasFileNotOwned, path));

            string label = Unix.ContextMenu.GetLabel(target, contextMenu, verb);
            var launch = AppBundle.GetLaunch(target, verb);

            string contentsDir = Paths.Combine(path, "Contents");
            Directory.CreateDirectory(contentsDir);
            PropertyList.Save(GetInfo(label, fileTypes), Paths.Combine(contentsDir, "Info.plist"));
            PropertyList.Save(GetWorkflow(GetShellScript(launch, verb.SingleElementOnly)), Paths.Combine(contentsDir, "document.wflow"));
        }
    }

    /// <summary>
    /// Returns the Uniform Type Identifiers of the files the context menu entry applies to.
    /// </summary>
    internal static IReadOnlyList<string> GetFileTypes(Model.Capabilities.ContextMenu contextMenu)
        => contextMenu.Target switch
        {
            ContextMenuTarget.ExecutableFiles => ["public.unix-executable", "public.executable"],
            ContextMenuTarget.Directories => ["public.folder"],
            ContextMenuTarget.All => ["public.item"],
            _ when contextMenu.Extensions is not [] => contextMenu.Extensions
                                                                  .Where(x => !string.IsNullOrEmpty(x.Value))
                                                                  .Select(x => LaunchServices.GetTypeForExtension(x.Value, allowDynamic: true))
                                                                  .WhereNotNull()
                                                                  .Distinct()
                                                                  .ToList() is {Count: > 0} utis
                ? utis
                : ["public.data"],
            _ => ["public.data"]
        };

    /// <summary>
    /// Generates the <c>Info.plist</c> of a Quick Action.
    /// </summary>
    internal static Dictionary<string, object> GetInfo(string label, IReadOnlyList<string> fileTypes)
    {
        var menuItem = PropertyList.Dict();
        menuItem["default"] = label;

        var requiredContext = PropertyList.Dict();
        requiredContext["NSApplicationIdentifier"] = "com.apple.finder";

        var service = PropertyList.Dict();
        service["NSBackgroundColorName"] = "background";
        service["NSIconName"] = "NSActionTemplate";
        service["NSMenuItem"] = menuItem;
        service["NSMessage"] = "runWorkflowAsService";
        service["NSRequiredContext"] = requiredContext;
        service["NSSendFileTypes"] = fileTypes.ToList();

        var info = PropertyList.Dict();
        info["NSServices"] = new List<object> {service};
        info[Marker] = true;
        return info;
    }

    /// <summary>
    /// Generates a shell script that runs a command for each file passed as an argument.
    /// </summary>
    /// <param name="launch">The command-line to run, with <see cref="CommandLine.Item"/> in place of the file.</param>
    /// <param name="singleElementOnly">Only run the command for the first file.</param>
    internal static string GetShellScript(AppBundle.Launch launch, bool singleElementOnly)
    {
        string command;
        if (launch.Terminal)
        {
            string[] script = ["on run argv", "set thePath to item 1 of argv", "tell application \"Terminal\"", "activate", $"do script {AppBundle.ToExpression(launch.Arguments, "thePath")}", "end tell", "end run"];
            command = "/usr/bin/osascript " + string.Join(" ", script.Select(x => "-e " + x.EscapeArgumentPosix())) + " \"$f\"";
        }
        else
        {
            command = string.Join(" ", launch.Arguments.Select(argument => argument.Length == 0
                ? "\"\""
                : string.Join("\"$f\"", argument.Split([CommandLine.Item], StringSplitOptions.None).Select(x => x.Length == 0 ? "" : x.EscapeArgumentPosix()))));
            command += " >/dev/null 2>&1 &";
        }

        return singleElementOnly
            ? $"f=\"$1\"\n{command}\n"
            : $"for f in \"$@\"; do\n\t{command}\ndone\n";
    }

    /// <summary>
    /// Generates an Automator workflow document that passes the selected files to a shell script.
    /// </summary>
    internal static Dictionary<string, object> GetWorkflow(string shellScript)
    {
        Dictionary<string, object> Dict(params (string key, object value)[] entries)
        {
            var dict = PropertyList.Dict();
            foreach (var (key, value) in entries) dict[key] = value;
            return dict;
        }

        var action = Dict(
            ("AMAccepts", Dict(("Container", "List"), ("Optional", true), ("Types", new List<string> {"com.apple.cocoa.string"}))),
            ("AMActionVersion", "2.0.3"),
            ("AMApplication", new List<string> {"Automator"}),
            ("AMParameterProperties", Dict(("COMMAND_STRING", Dict()), ("CheckedForUserDefaultShell", Dict()), ("inputMethod", Dict()), ("shell", Dict()), ("source", Dict()))),
            ("AMProvides", Dict(("Container", "List"), ("Types", new List<string> {"com.apple.cocoa.string"}))),
            ("ActionBundlePath", "/System/Library/Automator/Run Shell Script.action"),
            ("ActionName", "Run Shell Script"),
            ("ActionParameters", Dict(("COMMAND_STRING", shellScript), ("CheckedForUserDefaultShell", true), ("inputMethod", 1), ("shell", "/bin/sh"), ("source", ""))),
            ("BundleIdentifier", "com.apple.RunShellScript"),
            ("CFBundleVersion", "2.0.3"),
            ("CanShowSelectedItemsWhenRun", false),
            ("CanShowWhenRun", true),
            ("Category", new List<string> {"AMCategoryUtilities"}),
            ("Class Name", "RunShellScriptAction"),
            ("InputUUID", Guid.NewGuid().ToString().ToUpperInvariant()),
            ("Keywords", new List<string> {"Shell", "Script", "Command", "Run", "Unix"}),
            ("OutputUUID", Guid.NewGuid().ToString().ToUpperInvariant()),
            ("UUID", Guid.NewGuid().ToString().ToUpperInvariant()),
            ("UnlocalizedApplications", new List<string> {"Automator"}),
            ("isViewVisible", 1));

        return Dict(
            ("AMApplicationBuild", "521"),
            ("AMApplicationVersion", "2.10"),
            ("AMDocumentVersion", "2"),
            ("actions", new List<object> {Dict(("action", action), ("isViewVisible", 1))}),
            ("connectors", Dict()),
            ("workflowMetaData", Dict(
                ("applicationBundleIDsByPath", Dict()),
                ("applicationPaths", new List<string>()),
                ("inputTypeIdentifier", "com.apple.Automator.fileSystemObject"),
                ("outputTypeIdentifier", "com.apple.Automator.nothing"),
                ("presentationMode", 15),
                ("processesInput", 0),
                ("serviceApplicationBundleID", "com.apple.finder"),
                ("serviceApplicationPath", "/System/Library/CoreServices/Finder.app"),
                ("serviceInputTypeIdentifier", "com.apple.Automator.fileSystemObject"),
                ("serviceOutputTypeIdentifier", "com.apple.Automator.nothing"),
                ("serviceProcessesInput", 0),
                ("systemImageName", "NSActionTemplate"),
                ("useAutomaticInputType", 0),
                ("workflowTypeIdentifier", "com.apple.Automator.servicesMenu"))));
    }
    #endregion

    #region Remove
    /// <summary>
    /// Removes a context menu entry from the current system.
    /// </summary>
    /// <param name="contextMenu">The context menu entry to remove.</param>
    /// <param name="machineWide">Remove the context menu entry machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Remove(Model.Capabilities.ContextMenu contextMenu, bool machineWide)
    {
        #region Sanity checks
        if (contextMenu == null) throw new ArgumentNullException(nameof(contextMenu));
        #endregion

        foreach (var verb in contextMenu.Verbs)
        {
            string path = GetPath(contextMenu, verb, machineWide);
            if (!Directory.Exists(path)) continue;

            if (IsGenerated(path)) Directory.Delete(path, recursive: true);
            else Log.Warn(string.Format(Resources.AliasFileNotOwned, path));
        }
    }
    #endregion

    private static string GetPath(Model.Capabilities.ContextMenu contextMenu, Verb verb, bool machineWide)
        => Paths.Combine(
            machineWide ? "/Library" : Paths.Combine(Locations.HomeDir, "Library"),
            "Services",
            $"{FreeDesktop.FilePrefix}{FeedUri.Escape($"{Unix.ContextMenu.GetID(contextMenu)}/{verb.Name}")}.workflow");

    private static bool IsGenerated(string path)
    {
        string infoPath = Paths.Combine(path, "Contents", "Info.plist");
        try
        {
            return File.Exists(infoPath) && PropertyList.LoadDict(infoPath).GetBool(Marker);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
