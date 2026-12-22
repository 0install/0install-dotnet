// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.Commands.Basic;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Common base class for commands that manage <see cref="DesktopIntegration"/>.
/// </summary>
public abstract class IntegrationCommand : CliCommand
{
    /// <summary>Do not download the application itself yet.</summary>
    protected bool NoDownload;

    /// <summary>Apply the operation machine-wide instead of just for the current user.</summary>
    internal bool MachineWide { get; set; }

    /// <inheritdoc/>
    protected IntegrationCommand(ICommandHandler handler)
        : base(handler)
    {
        Options.Add("o|offline", () => Resources.OptionOffline, _ => Config.NetworkUse = NetworkLevel.Offline);
        Options.Add("r|refresh", () => Resources.OptionRefresh, _ => FeedManager.Refresh = true);

        Options.Add("m|machine", () => Resources.OptionMachine, _ => MachineWide = true);
    }

    /// <inheritdoc/>
    public override void Parse(IReadOnlyList<string> args)
    {
        base.Parse(args);

        if (MachineWide && !OSUtils.IsAdmin)
            throw new NotAdminException(Resources.MustBeAdminForMachineWide);
    }

    /// <summary>
    /// Ensures that the current Zero Install instance is deployed to a location suitable for the requested operation.
    /// </summary>
    /// <remarks>
    /// This should be called before performing any operations that persist <see cref="Locations.InstallBase"/>, e.g. in generated shortcuts or stubs.
    /// Do not call this for operations that only remove things from the system.
    /// </remarks>
    /// <exception cref="NotSupportedException">Zero Install is running in portable mode.</exception>
    /// <exception cref="NeedsDeployedInstanceException">Zero Install is either not deployed or deployed per-user while running a <see cref="MachineWide"/> operation.</exception>
    protected internal virtual void EnsureIsDeployed()
    {
        if (Locations.IsPortable) throw new NotSupportedException(string.Format(Resources.NoIntegrationFromPortable, "0install self deploy"));
        if (!ZeroInstallInstance.IsDeployed) throw new NeedsDeployedInstanceException(Resources.NoIntegrationDeployRequired, MachineWide);
        if (MachineWide && !ZeroInstallInstance.IsMachineWide) throw new NeedsDeployedInstanceException(Resources.NoMachineWideIntegrationFromPerUser, MachineWide);
    }

    /// <summary>
    /// Finds an existing <see cref="AppEntry"/> or creates a new one for a specific interface URI.
    /// </summary>
    /// <param name="integrationManager">Manages desktop integration operations.</param>
    /// <param name="interfaceUri">The interface URI to create an <see cref="AppEntry"/> for. Will be updated if <see cref="Feed.ReplacedBy"/> is set and accepted by the user.</param>
    protected virtual AppEntry GetAppEntry(IIntegrationManager integrationManager, ref FeedUri interfaceUri)
    {
        #region Sanity checks
        if (integrationManager == null) throw new ArgumentNullException(nameof(integrationManager));
        if (interfaceUri == null) throw new ArgumentNullException(nameof(interfaceUri));
        #endregion

        if (interfaceUri.IsPetName)
        {
            var namedEntry = integrationManager.AppList.GetEntry(interfaceUri)
                          ?? throw new UriFormatException(string.Format(Resources.AppNameNotFound, interfaceUri.PetName));
            var feedUri = namedEntry.EffectiveRequirements.InterfaceUri;
            EnsureAllowed(feedUri);

            var newTarget = GetTarget(ref feedUri, out bool feedReplaced);
            if (feedReplaced)
            {
                ReplaceFeed(integrationManager, namedEntry, newTarget);
                BackgroundDownload(namedEntry.InterfaceUri);
            }

            Handler.FeedUri = feedUri;
            return namedEntry;
        }

        var existingEntry = integrationManager.AppList.GetEntry(interfaceUri);

        EnsureAllowed(interfaceUri);

        var target = GetTarget(ref interfaceUri, out bool replaced);
        return existingEntry == null
            ? CreateAppEntry(integrationManager, target)
            : replaced
                ? ReplaceAppEntry(integrationManager, existingEntry, target)
                : existingEntry;
    }

    /// <summary>
    /// Gets the feed for an interface URI. Offers to switch to a replacement feed if <see cref="Feed.ReplacedBy"/> is set.
    /// </summary>
    /// <param name="interfaceUri">The interface URI to get the feed for. Will be updated if <see cref="Feed.ReplacedBy"/> is set and accepted by the user.</param>
    /// <param name="replaced">Indicates whether <paramref name="interfaceUri"/> was replaced.</param>
    protected FeedTarget GetTarget(ref FeedUri interfaceUri, out bool replaced)
    {
        var feed = FeedManager[interfaceUri];

        if (feed.ReplacedBy?.Target != null
         && Handler.Ask(string.Format(Resources.FeedReplacedAsk, feed.Name, feed.Uri, feed.ReplacedBy.Target), defaultAnswer: false, alternateMessage: string.Format(Resources.FeedReplaced, interfaceUri, feed.ReplacedBy.Target)))
        {
            interfaceUri = feed.ReplacedBy.Target;
            EnsureAllowed(interfaceUri);
            feed = FeedManager.GetFresh(interfaceUri);
            replaced = true;
        }
        else replaced = false;

        return new FeedTarget(interfaceUri, feed);
    }

    private AppEntry ReplaceAppEntry(IIntegrationManager integrationManager, AppEntry entry, FeedTarget newTarget)
    {
        integrationManager.RemoveApp(entry);
        var newEntry = CreateAppEntry(integrationManager, newTarget);
        if (entry.AccessPoints != null)
            integrationManager.AddAccessPoints(newEntry, newTarget.Feed, entry.AccessPoints.Entries);
        return newEntry;
    }

    /// <summary>
    /// Makes an existing named app use a different feed. Keeps all other <see cref="Requirements"/>, including restrictions on the version of the app itself.
    /// </summary>
    protected static void ReplaceFeed(IIntegrationManager integrationManager, AppEntry namedEntry, FeedTarget newTarget)
    {
        var requirements = namedEntry.EffectiveRequirements;

        // Version restrictions are stored by interface URI
        var versions = requirements.Versions;
        requirements.Versions = null;
        requirements.InterfaceUri = newTarget.Uri;
        if (versions != null) requirements.Versions = versions;

        integrationManager.UpdateApp(namedEntry, newTarget.Feed, requirements);
    }

    private AppEntry CreateAppEntry(IIntegrationManager integrationManager, FeedTarget target)
    {
        BackgroundDownload(target.Uri);

        try
        {
            Log.Info($"Creating app entry for {target.Uri.ToStringRfc()}");
            return integrationManager.AddApp(target);
        }
        catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException))
        {
            Log.Warn($"Attempting to handle race condition while creating app entry for {target.Uri.ToStringRfc()}");
            return integrationManager.AppList[target.Uri];
        }
    }

    /// <summary>
    /// Pre-download application in a background process for later use.
    /// </summary>
    protected internal virtual void BackgroundDownload(FeedUri interfaceUri)
    {
        if (!NoDownload && Config.EffectiveNetworkUse == NetworkLevel.Full)
        {
            Log.Info("Starting background download for later use");
            StartCommandBackground(Download.Name, ["--batch", ..BackgroundDownloadArgs, interfaceUri.ToStringRfc()]);
        }
    }

    /// <summary>
    /// Additional arguments to pass to the command started by <see cref="BackgroundDownload"/>.
    /// </summary>
    protected virtual IEnumerable<string> BackgroundDownloadArgs => [];
}
