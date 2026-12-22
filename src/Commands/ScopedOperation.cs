// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.Commands.Desktop;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Services;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.Commands;

/// <summary>
/// Common base class for Zero Install operations that require scoped dependency resolution.
/// </summary>
/// <param name="handler">A callback object used when the user needs to be asked questions or informed about download and IO tasks.</param>
public abstract class ScopedOperation(ITaskHandler handler) : ServiceProvider(handler)
{
    /// <summary>
    /// Converts an interface or feed URI to its canonical representation.
    /// </summary>
    /// <exception cref="UriFormatException"><paramref name="uri"/> is an invalid interface URI.</exception>
    [SuppressMessage("Microsoft.Design", "CA1054:UriParametersShouldNotBeStrings", MessageId = "0#", Justification = "This method handles a number of non-standard URI types which cannot be represented by the regular Uri class.")]
    public FeedUri GetCanonicalUri(string uri)
    {
        if (string.IsNullOrEmpty(uri)) throw new UriFormatException();

        try
        {
            if (uri.StartsWithIgnoreCase("file://")) return new(uri);
            if (uri.StartsWithIgnoreCase("file:/")) throw new UriFormatException(Resources.FilePrefixAbsoluteUsage);
            if (uri.StartsWithIgnoreCase("file:", out string? path)) return new(Paths.Absolute(path));
            if (uri.StartsWithIgnoreCase("http:") || uri.StartsWithIgnoreCase("https:")) return new(uri);
            if (uri.StartsWithIgnoreCase($"{FeedUri.PetNameScheme}:")) return FeedUri.ParseAppIdentifier(uri);

            var appLists = GetAppLists(LoadAppList(machineWide: false), new(() => LoadAppList(machineWide: true)));
            if (TryResolveApp(uri, appLists) is {} resolvedApp) return resolvedApp;

            if (Paths.IsAbsolute(uri)) return new(uri);

            path = Paths.Absolute(WindowsUtils.IsWindows ? Environment.ExpandEnvironmentVariables(uri) : uri);
            if (File.Exists(path)) return new(path);

            if (TryResolveCatalog(uri) is {} resolvedCatalog) return resolvedCatalog;

            return new(path);
        }
        #region Error handling
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new UriFormatException(string.Format(Resources.InvalidFeedUri, uri), ex);
        }
        #endregion
    }

    /// <summary>
    /// Converts an interface or feed URI to its canonical representation. Unlike <see cref="GetCanonicalUri"/>, this resolves named apps to the interface URI they point to.
    /// </summary>
    /// <remarks>Use this for operations on feeds and interfaces rather than on entries in an <see cref="AppList"/>.</remarks>
    /// <exception cref="UriFormatException"><paramref name="uri"/> is an invalid interface URI or no app with the specified pet-name was found.</exception>
    [SuppressMessage("Microsoft.Design", "CA1054:UriParametersShouldNotBeStrings", MessageId = "0#", Justification = "This method handles a number of non-standard URI types which cannot be represented by the regular Uri class.")]
    public FeedUri GetCanonicalInterfaceUri(string uri)
    {
        var result = GetCanonicalUri(uri);
        return result.IsPetName
            ? GetNamedApp(result).EffectiveRequirements.InterfaceUri
            : result;
    }

    /// <summary>
    /// Enumerates the per-user <see cref="AppList"/> first and the machine-wide one second, loading the latter only if needed.
    /// </summary>
    private static IEnumerable<AppList> GetAppLists(AppList user, Lazy<AppList> machineWide)
    {
        yield return user;
        yield return machineWide.Value;
    }

    /// <summary>
    /// Loads the per-user or machine-wide <see cref="AppList"/>.
    /// </summary>
    protected internal virtual AppList LoadAppList(bool machineWide)
        => AppList.LoadSafe(machineWide);

    private static FeedUri? TryResolveApp(string uri, IEnumerable<AppList> appLists)
    {
        const string aliasPrefix = "alias:";
        if (uri.StartsWithIgnoreCase(aliasPrefix, out string? aliasName))
        {
            return appLists.Select(x => x.ResolveAlias(aliasName)).WhereNotNull().FirstOrDefault()
                ?? throw new UriFormatException(string.Format(Resources.AliasNotFound, aliasName));
        }

        // Check both pet-names and aliases in one list before moving on to the next, so that per-user aliases take precedence over machine-wide pet-names
        foreach (var appList in appLists)
        {
            if (SafeName.IsValid(uri) && appList.GetEntry(uri) is {} entry)
            {
                Log.Info(string.Format(Resources.ResolvedUsingAppName, uri, entry.InterfaceUri.ToStringRfc()));
                return entry.InterfaceUri;
            }

            if (appList.ResolveAlias(uri) is {} result)
            {
                Log.Info(string.Format(Resources.ResolvedUsingAlias, uri, result));
                return result;
            }
        }
        return null;
    }

    /// <summary>
    /// Gets the <see cref="AppEntry"/> for a named app from the per-user or machine-wide <see cref="AppList"/>.
    /// </summary>
    /// <param name="uri">A <see cref="FeedUri"/> with <see cref="FeedUri.IsPetName"/> set.</param>
    /// <exception cref="UriFormatException">No app with the specified pet-name was found.</exception>
    protected AppEntry GetNamedApp(FeedUri uri)
        => LoadAppList(machineWide: false).GetEntry(uri)
        ?? LoadAppList(machineWide: true).GetEntry(uri)
        ?? throw new UriFormatException(string.Format(Resources.AppNameNotFound, uri.PetName));

    private FeedUri? TryResolveCatalog(string shortName)
    {
        if (FindByShortName(shortName) is {} feed)
        {
            Log.Info(string.Format(Resources.ResolvedUsingCatalog, shortName, feed.Uri));
            return feed.Uri;
        }
        else return null;
    }

    /// <summary>
    /// Ensures that the current config does not prohibit the use of the specified feed URI.
    /// </summary>
    /// <exception cref="WebException"><see cref="Config.KioskMode"/> is <c>true</c> and the <paramref name="uri"/> is not the <see cref="Catalog"/>.</exception>
    protected void EnsureAllowed(FeedUri uri)
    {
        if (!Config.KioskMode) return;
        if (uri == Config.SelfUpdateUri) return;
        if (CatalogManager.TryGetCached()?.ContainsFeed(uri) ?? false) return;
        if (CatalogManager.TryGetOnline()?.ContainsFeed(uri) ?? true) return;

        throw new WebException(string.Format(Resources.KioskModeNotInCatalog, uri));
    }

    /// <summary>
    /// Uses <see cref="Catalog.FindByShortName"/> to find a <see cref="Feed"/> matching a specific short name.
    /// </summary>
    /// <param name="shortName">The short name to look for. Must match either <see cref="Feed.Name"/> or <see cref="EntryPoint.BinaryName"/> of <see cref="Command.NameRun"/>.</param>
    /// <returns>The first matching <see cref="Feed"/>; <c>null</c> if no match was found.</returns>
    /// <remarks>Handles caching based on <see cref="FeedManager.Refresh"/> flag.</remarks>
    protected Feed? FindByShortName(string shortName)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(shortName)) throw new ArgumentNullException(nameof(shortName));
        #endregion

        Feed? Cached() => CatalogManager.TryGetCached()?.FindByShortName(shortName);
        Feed? Online() => CatalogManager.TryGetOnline()?.FindByShortName(shortName);

        if (FeedManager.Refresh)
            return Online();
        else if (Config.EffectiveNetworkUse == NetworkLevel.Full)
            return Cached() ?? Online();
        else
            return Cached();
    }

    /// <summary>
    /// Automatically updates Zero Install itself in a background process.
    /// </summary>
    /// <returns><c>true</c> if a background check was started; <c>false</c> if an update check was not due.</returns>
    protected bool BackgroundSelfUpdate()
    {
        if (ZeroInstallInstance.IsDeployed
         && !ZeroInstallInstance.IsMachineWide
         && Environment.UserInteractive
         && Config.EffectiveNetworkUse >= MinimumNetworkUseForBackgroundSelfUpdate
         && Config.SelfUpdateUri is {} uri
         && FeedManager.IsStale(uri)
         && !FeedManager.RateLimit(uri))
        {
            Log.Info("Starting periodic background self-update check");
            StartCommandBackground(Self.Name, Self.Update.Name, "--batch");
            return true;
        }
        else return false;
    }

    /// <summary>
    /// The minimum <see cref="Config.EffectiveNetworkUse"/> at which <see cref="BackgroundSelfUpdate"/> will consider an update check.
    /// </summary>
    protected virtual NetworkLevel MinimumNetworkUseForBackgroundSelfUpdate => NetworkLevel.Full;

    /// <summary>
    /// Starts executing a command in a background process. Returns immediately.
    /// </summary>
    /// <param name="command">The name of the command to execute.</param>
    /// <param name="args">Additional arguments to pass to the command.</param>
    protected static void StartCommandBackground(string command, params string[] args)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(command)) throw new ArgumentNullException(nameof(command));
        #endregion

        if (ProgramUtils.GuiStartInfo([command, "--background", ..args]) is {} startInfo)
        {
            try
            {
                startInfo.WorkingDirectory = Locations.InstallBase; // Avoid locking the user's working directory
                startInfo.Start();
            }
            #region Error handling
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {}
            #endregion
        }
        else Log.Info("Skipping background command because there is no GUI subsystem available");
    }
}
