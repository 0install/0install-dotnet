// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Info;
using NanoByte.Common.Native;
using ZeroInstall.Services;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Implementations;
using ZeroInstall.Store.Trust;

#if NETFRAMEWORK
using System.Diagnostics;
#endif

namespace ZeroInstall.Commands;

/// <summary>
/// Provides information about the currently running instance of Zero Install.
/// </summary>
public static class ZeroInstallInstance
{
    /// <summary>
    /// The current version of Zero Install.
    /// </summary>
    public static ImplementationVersion Version { get; }
        = GetZeroInstallForWindowsVersion()
       ?? ImplementationVersion.FromSemVer(AppInfo.Load(typeof(ZeroInstallInstance).Assembly).Version ?? "1.0.0-pre");

    private static ImplementationVersion? GetZeroInstallForWindowsVersion()
    {
#if NETFRAMEWORK
        string path = Paths.Combine(Locations.InstallBase, "0install-win.exe");
        if (!File.Exists(path)) return null;

        try
        {
            return ImplementationVersion.FromSemVer(FileVersionInfo.GetVersionInfo(path).ProductVersion);
        }
        catch
#endif
        {
            return null;
        }
    }

    private sealed class DeploymentRootCache(string installBase, string root)
    {
        public string InstallBase { get; } = installBase;
        public string Root { get; } = root;
    }

    /// <summary>Immutable, so that reading and replacing the reference is atomic.</summary>
    private static volatile DeploymentRootCache? _deploymentRoot;

    /// <summary>
    /// The root directory of the current Zero Install deployment.
    /// </summary>
    /// <remarks>
    /// Use this to get the directory containing the Zero Install deployment as a whole (e.g., in the form of an app bundle).
    /// Use <see cref="Locations.InstallBase"/> instead to get the directory containing Zero Install's binaries.
    /// </remarks>
    public static string DeploymentRoot
    {
        get
        {
            // Recompute if Locations.InstallBase was overridden
            string installBase = Locations.InstallBase;
            var cached = _deploymentRoot;
            if (cached == null || cached.InstallBase != installBase)
                _deploymentRoot = cached = new(installBase, GetDeploymentRoot(installBase));
            return cached.Root;
        }
    }

    private static string GetDeploymentRoot(string installBase)
        => UnixUtils.IsMacOSX
        && new DirectoryInfo(installBase) is { Name: "MacOS", Parent: { Name: "Contents", Parent: {} root } }
        && ZeroInstallDeployment.IsAppBundle(root.FullName)
            ? root.FullName
            : installBase;

    /// <summary>
    /// Indicates whether the current Zero Install deployment is a macOS app bundle.
    /// </summary>
    internal static bool IsAppBundle => ZeroInstallDeployment.UsesAppBundleLayout(DeploymentRoot);

    /// <summary>
    /// Indicates whether the current Zero Install instance is deployed to a registered location.
    /// On Unixoid systems, an instance whose binary directory is in the <c>PATH</c> also counts as deployed.
    /// </summary>
    public static bool IsDeployed
        => IsAtRegisteredLocation
        || !Locations.IsPortable && UnixUtils.IsUnix && Locations.IsInSearchPath(Locations.InstallBase);

    /// <summary>
    /// Indicates whether the current Zero Install instance is deployed to a location registered by <c>0install self deploy</c>.
    /// </summary>
    private static bool IsAtRegisteredLocation
        => !Locations.IsPortable
        && (Paths.AreEqual(ZeroInstallDeployment.GetPath(machineWide: false), DeploymentRoot)
         || Paths.AreEqual(ZeroInstallDeployment.GetPath(machineWide: true), DeploymentRoot));

    /// <summary>
    /// Indicates whether Zero Install is running from a machine-wide location.
    /// </summary>
    public static bool IsMachineWide
    {
        get
        {
            if (Locations.IsPortable) return false;
            if (ZeroInstallDeployment.GetPath(machineWide: true) is {} path)
                return Paths.AreEqual(path, DeploymentRoot);
            return !Locations.InstallBase.StartsWith(Locations.HomeDir);
        }
    }

    /// <summary>
    /// Indicates whether the current Zero Install instance is in library mode.
    /// </summary>
    public static bool IsLibraryMode
        => !Locations.IsPortable
        && IsDeployed
        && ZeroInstallDeployment.IsLibraryMode(IsMachineWide);

    /// <summary>
    /// Indicates whether the current Zero Install instance is integrated into the desktop environment.
    /// </summary>
    public static bool IsIntegrated
        => (WindowsUtils.IsWindows || UnixUtils.IsUnix && !UnixUtils.IsMacOSX)
        && IsAtRegisteredLocation
        && !IsLibraryMode;

    /// <summary>
    /// Indicates whether the current Zero Install instance can update itself.
    /// </summary>
    public static bool IsSelfUpdatable
        => !ImplementationStoreUtils.IsImplementation(Locations.InstallBase, out _);

    /// <summary>
    /// Silently checks if an update for Zero Install is available.
    /// </summary>
    /// <returns>The version number of the newest available update; <c>null</c> if no update is available.</returns>
    public static ImplementationVersion? SilentUpdateCheck()
    {
        if (!IsSelfUpdatable) return null;

        using var handler = new SilentTaskHandler();
        var services = new ServiceProvider(handler) {FeedManager = {Refresh = true}};
        if (services.Config is {EffectiveNetworkUse: NetworkLevel.Offline} or {SelfUpdateUri: null}) return null;

        try
        {
            var selections = services.Solver.Solve(services.Config.SelfUpdateUri);
            var newVersion = selections.MainImplementation.Version;
            return (newVersion > Version) ? newVersion : null;
        }
        #region Error handling
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (WebException ex)
        {
            Log.Debug(ex);
            return null;
        }
        catch (Exception ex) when (ex is UriFormatException or IOException or UnauthorizedAccessException or SignatureException or SolverException or InvalidDataException)
        {
            Log.Warn("Problem with silent self-update check", ex);
            return null;
        }
        #endregion
    }

    /// <summary>
    /// Tries to find a deployment of Zero Install that is not the currently running instance.
    /// </summary>
    /// <param name="needsMachineWide"><c>true</c> if a machine-wide deployment is required; <c>false</c> if a user-specific deployment will also do.</param>
    /// <returns>The directory path of a deployment of Zero Install; <c>null</c> if none was found.</returns>
    public static string? FindOtherDeployment(bool needsMachineWide = false)
    {
        static string? Get(bool machineWide)
            => ZeroInstallDeployment.GetPath(machineWide) is {} path
            && !Paths.AreEqual(path, DeploymentRoot)
                ? path
                : null;

        return needsMachineWide
            ? Get(machineWide: true)
            : Get(machineWide: false) ?? Get(machineWide: true);
    }
}
