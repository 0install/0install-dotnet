// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains control logic for applying <see cref="BrowserNativeMessaging"/> on macOS systems.
/// </summary>
public static class BrowserNativeMessagingHost
{
    /// <summary>
    /// Registers a browser native messaging host in the current system.
    /// </summary>
    /// <param name="target">The application being integrated.</param>
    /// <param name="capability">The native messaging host to register.</param>
    /// <param name="machineWide">Register the native messaging host machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Register(FeedTarget target, BrowserNativeMessaging capability, bool machineWide)
    {
        #region Sanity checks
        if (capability == null) throw new ArgumentNullException(nameof(capability));
        #endregion

        Unix.BrowserNativeMessagingHost.Register(target, capability, machineWide, machineWide ? MachineDirs : UserDirs);
    }

    /// <summary>
    /// Unregisters a browser native messaging host in the current system.
    /// </summary>
    /// <param name="capability">The native messaging host to remove.</param>
    /// <param name="machineWide">The native messaging host was registered machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Unregister(BrowserNativeMessaging capability, bool machineWide)
    {
        #region Sanity checks
        if (capability == null) throw new ArgumentNullException(nameof(capability));
        #endregion

        Unix.BrowserNativeMessagingHost.Unregister(capability, machineWide, machineWide ? MachineDirs : UserDirs);
    }

    /// <summary>
    /// Maps browser names to the directories they read per-user native messaging manifests from.
    /// </summary>
    /// <remarks>A property rather than a field, so that changes to <see cref="Locations.HomeDir"/> are picked up.</remarks>
    internal static IReadOnlyDictionary<string, string> UserDirs => new Dictionary<string, string>
    {
        [KnownBrowsers.Firefox] = ApplicationSupport("Mozilla"),
        [KnownBrowsers.Chrome] = ApplicationSupport("Google/Chrome"),
        [KnownBrowsers.Chromium] = ApplicationSupport("Chromium"),
        [KnownBrowsers.Edge] = ApplicationSupport("Microsoft Edge"),
        [KnownBrowsers.Brave] = ApplicationSupport("BraveSoftware/Brave-Browser"),
        [KnownBrowsers.Vivaldi] = ApplicationSupport("Vivaldi")
        // Opera: location not documented
    };

    private static string ApplicationSupport(string name)
        => Paths.Combine(Locations.HomeDir, "Library", "Application Support", name, "NativeMessagingHosts");

    /// <summary>
    /// Maps browser names to the directories they read machine-wide native messaging manifests from.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> MachineDirs = new Dictionary<string, string>
    {
        [KnownBrowsers.Firefox] = "/Library/Application Support/Mozilla/NativeMessagingHosts",
        [KnownBrowsers.Chrome] = "/Library/Google/Chrome/NativeMessagingHosts",
        [KnownBrowsers.Chromium] = "/Library/Application Support/Chromium/NativeMessagingHosts",
        [KnownBrowsers.Edge] = "/Library/Microsoft/Edge/NativeMessagingHosts"
        // Brave, Vivaldi, Opera: location not documented
    };
}
