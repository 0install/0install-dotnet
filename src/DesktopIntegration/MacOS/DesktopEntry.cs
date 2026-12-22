// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Utility class for creating app bundles, desktop aliases and launch agents on macOS.
/// </summary>
public static class DesktopEntry
{
    #region Menu entries
    /// <summary>
    /// Makes an application available in the Applications folder, Launchpad and Spotlight.
    /// </summary>
    /// <param name="menuEntry">Information about the entry to be created.</param>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="machineWide">Create the entry machine-wide instead of just for the current user.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Create(MenuEntry menuEntry, AppEntry appEntry, FeedTarget target, IIconStore iconStore, bool machineWide)
    {
        #region Sanity checks
        if (menuEntry == null) throw new ArgumentNullException(nameof(menuEntry));
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        AppBundle.Add(appEntry, target, new(GetID(menuEntry), Launch: AppBundle.GetLaunch(target, menuEntry.Command)), iconStore, machineWide, menuEntry.Category);
    }

    /// <summary>
    /// Removes an application from the Applications folder, unless the app bundle is still needed for something else.
    /// </summary>
    /// <param name="menuEntry">Information about the entry to be removed.</param>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="machineWide">The entry was created machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Remove(MenuEntry menuEntry, AppEntry appEntry, bool machineWide)
    {
        #region Sanity checks
        if (menuEntry == null) throw new ArgumentNullException(nameof(menuEntry));
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        #endregion

        AppBundle.Remove(appEntry, GetID(menuEntry), isDefault: false, machineWide);
    }

    private static string GetID(MenuEntry menuEntry) => $"menu-entry/{menuEntry.Category}/{menuEntry.Name}";
    #endregion

    #region Desktop icons
    /// <summary>
    /// Creates a Finder alias on the desktop pointing to the app bundle of an application.
    /// </summary>
    /// <param name="desktopIcon">Information about the alias to be created.</param>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="machineWide">Create the alias machine-wide instead of just for the current user. Not supported, will do nothing.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Create(DesktopIcon desktopIcon, AppEntry appEntry, FeedTarget target, IIconStore iconStore, bool machineWide)
    {
        #region Sanity checks
        if (desktopIcon == null) throw new ArgumentNullException(nameof(desktopIcon));
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        if (machineWide)
        {
            Log.Info($"Skipping '{desktopIcon}' because there is no machine-wide desktop on macOS");
            return;
        }

        string aliasPath = GetDesktopIconPath(desktopIcon);
        string bundlePath = AppBundle.GetPath(appEntry, machineWide);
        if (Directory.Exists(aliasPath) || File.Exists(aliasPath) && !IsAliasTo(aliasPath, bundlePath))
            throw new IOException(string.Format(Resources.AliasFileNotOwned, aliasPath));

        AppBundle.Add(appEntry, target, new(GetID(desktopIcon), Launch: AppBundle.GetLaunch(target, desktopIcon.Command)), iconStore, machineWide);

        if (File.Exists(aliasPath)) File.Delete(aliasPath);
        Directory.CreateDirectory(Path.GetDirectoryName(aliasPath)!);
        LaunchServices.CreateAlias(bundlePath, aliasPath);
    }

    /// <summary>
    /// Removes a Finder alias from the desktop.
    /// </summary>
    /// <param name="desktopIcon">Information about the alias to be removed.</param>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="machineWide">The alias was created machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Remove(DesktopIcon desktopIcon, AppEntry appEntry, bool machineWide)
    {
        #region Sanity checks
        if (desktopIcon == null) throw new ArgumentNullException(nameof(desktopIcon));
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        #endregion

        if (machineWide) return;

        string aliasPath = GetDesktopIconPath(desktopIcon);
        if (File.Exists(aliasPath))
        {
            if (IsAliasTo(aliasPath, AppBundle.GetPath(appEntry, machineWide))) File.Delete(aliasPath);
            else Log.Warn(string.Format(Resources.AliasFileNotOwned, aliasPath));
        }

        AppBundle.Remove(appEntry, GetID(desktopIcon), isDefault: false, machineWide);
    }

    private static string GetID(DesktopIcon desktopIcon) => $"desktop-icon/{desktopIcon.Name}";

    private static string GetDesktopIconPath(DesktopIcon desktopIcon)
        => Paths.Combine(Locations.HomeDir, "Desktop", desktopIcon.Name ?? "");

    /// <summary>
    /// Determines whether a file is a Finder alias pointing to a specific app bundle.
    /// </summary>
    internal static bool IsAliasTo(string aliasPath, string bundlePath)
    {
        byte[] data = File.ReadAllBytes(aliasPath);
        if (data.Length < 4 || Encoding.ASCII.GetString(data, 0, 4) != "book") return false;

        byte[] name = Encoding.UTF8.GetBytes(Path.GetFileName(bundlePath));
        byte[] needle = [..BitConverter.GetBytes(name.Length), 1, 1, 0, 0, ..name]; // Length (little-endian), string type, content
        for (int i = 0; i <= data.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && data[i + j] == needle[j]) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }
    #endregion

    #region Auto-start
    private const string AutoStartMarker = "ZeroInstallGenerated";

    /// <summary>
    /// Creates a launch agent that starts an application when the user logs in.
    /// </summary>
    /// <param name="autoStart">Information about the launch agent to be created.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="machineWide">Create the launch agent machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Create(AutoStart autoStart, FeedTarget target, IIconStore iconStore, bool machineWide)
    {
        #region Sanity checks
        if (autoStart == null) throw new ArgumentNullException(nameof(autoStart));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        string path = GetAutoStartPath(autoStart, machineWide);
        if (Directory.Exists(path) || File.Exists(path) && !IsGeneratedLaunchAgent(path))
            throw new IOException(string.Format(Resources.AliasFileNotOwned, path));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        PropertyList.Save(GetLaunchAgent(autoStart, target), path);
    }

    /// <summary>
    /// Generates a launch agent definition.
    /// </summary>
    internal static Dictionary<string, object> GetLaunchAgent(AutoStart autoStart, FeedTarget target)
    {
        var dict = PropertyList.Dict();
        dict["Label"] = GetAutoStartLabel(autoStart);
        dict["ProgramArguments"] = CommandLine.GetRunArguments(target.Uri, target.GetExplicitCommand(autoStart.Command)).Prepend(CommandLine.GetLauncher(gui: true)).ToList();
        dict["RunAtLoad"] = true;
        dict["ProcessType"] = "Interactive";
        dict[AutoStartMarker] = true;
        return dict;
    }

    /// <summary>
    /// Removes a launch agent.
    /// </summary>
    /// <param name="autoStart">Information about the launch agent to be removed.</param>
    /// <param name="machineWide">The launch agent was created machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Remove(AutoStart autoStart, bool machineWide)
    {
        #region Sanity checks
        if (autoStart == null) throw new ArgumentNullException(nameof(autoStart));
        #endregion

        string path = GetAutoStartPath(autoStart, machineWide);
        if (!File.Exists(path)) return;

        if (IsGeneratedLaunchAgent(path)) File.Delete(path);
        else Log.Warn(string.Format(Resources.AliasFileNotOwned, path));
    }

    private static string GetAutoStartLabel(AutoStart autoStart)
        => $"net.0install.autostart.{FeedUri.Escape(autoStart.Name ?? "")}";

    private static string GetAutoStartPath(AutoStart autoStart, bool machineWide)
        => Paths.Combine(
            machineWide ? "/Library" : Paths.Combine(Locations.HomeDir, "Library"),
            "LaunchAgents",
            GetAutoStartLabel(autoStart) + ".plist");

    private static bool IsGeneratedLaunchAgent(string path)
    {
        try
        {
            return PropertyList.LoadDict(path).GetBool(AutoStartMarker);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
    #endregion

    /// <summary>
    /// Updates databases used by the desktop environment to reflect changes to desktop integration.
    /// </summary>
    /// <param name="machineWide">Update the machine-wide databases instead of those of the current user.</param>
    /// <remarks>App bundles are registered with Launch Services individually. This only refreshes the Services menu, which contains Quick Actions.</remarks>
    internal static void UpdateDatabases(bool machineWide)
        => FreeDesktop.TryRun("/System/Library/CoreServices/pbs", ["-update"], warnOnFailure: false);
}
