// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;
using ZeroInstall.Model.Selection;
using ZeroInstall.Store.Implementations;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Updates all applications in the <see cref="AppList"/>.
/// </summary>
public class UpdateApps : IntegrationCommand
{
    public const string Name = "update-all";
    public const string AltName = "update-apps";
    public override string Description => Resources.DescriptionUpdateApps;
    public override string Usage => "[OPTIONS]";
    protected override int AdditionalArgsMax => 0;

    private bool _clean;

    /// <inheritdoc/>
    public UpdateApps(ICommandHandler handler)
        : base(handler)
    {
        AddDiscoverOptions();

        Options.Add("c|clean", () => Resources.OptionClean, _ => _clean = true);
    }

    /// <inheritdoc/>
    public override ExitCode Execute()
    {
        if (_clean && ImplementationStore.NeedsAdminToRemove() && !ZeroInstallInstance.IsLibraryMode)
            throw new NotAdminException();

        var (apps, skippedApps) = GetApps();
        if (apps is [var app]) Handler.FeedUri = app.InterfaceUri;

        var implementations = SolveAll(apps);
        DownloadUncachedImplementations(implementations);
        BackgroundSelfUpdate();

        if (_clean)
        {
            Handler.CancellationToken.ThrowIfCancellationRequested();
            CleanImplementations([..implementations, ..GetCachedImplementations(skippedApps)]);
        }

        return ExitCode.OK;
    }

    /// <summary>
    /// Gets the apps to update and the apps to skip, because they have auto-update turned off or are restricted to other machines.
    /// </summary>
    private (List<Requirements> apps, List<Requirements> skippedApps) GetApps()
    {
        var entries = AppList.LoadSafe(MachineWide).Entries.ToLookup(
            entry => entry.AutoUpdate && entry.IsForCurrentMachine(),
            entry => entry.EffectiveRequirements);
        return (entries[true].ToList(), entries[false].ToList());
    }

    private ICollection<ImplementationSelection> SolveAll(IEnumerable<Requirements> apps)
    {
        FeedManager.Refresh = true;

        try
        {
            return AsParallel(apps)
                  .SelectMany(requirements => Solver.Solve(requirements).Implementations)
                  .Distinct(ManifestDigestPartialEqualityComparer<ImplementationSelection>.Instance)
                  .ToList();
        }
        catch (AggregateException ex)
        {
            throw ex.RethrowFirstInner();
        }
    }

    private void DownloadUncachedImplementations(IEnumerable<ImplementationSelection> implementations)
    {
        var uncachedImplementations = SelectionsManager.GetUncached(implementations).ToList();
        if (uncachedImplementations is []) return;

        Handler.ShowSelections(new()
        {
            InterfaceUri = new(FeedUri.FakePrefix + "https://0install.net/update-all"),
            Implementations = {uncachedImplementations}
        }, FeedManager);
        FetchAll(SelectionsManager.GetImplementations(uncachedImplementations));
    }

    /// <summary>
    /// Gets the cached implementations used by <paramref name="apps"/> without downloading anything. Ignores apps that are not fully cached.
    /// </summary>
    private IEnumerable<ImplementationSelection> GetCachedImplementations(IEnumerable<Requirements> apps)
    {
        FeedManager.Refresh = false; // Refreshing would download feeds even when offline
        SelectionCandidateProvider.Clear(); // Pick up newly downloaded implementations

        return apps.Select(TrySolveOffline)
                   .WhereNotNull()
                   .SelectMany(selections => selections.Implementations);
    }

    private void CleanImplementations(IEnumerable<ImplementationSelection> implementations)
    {
        var digestsToKeep = implementations.Select(x => x.ManifestDigest);
        var digestsToRemove = ImplementationStore.ListAll().Except(digestsToKeep, ManifestDigestPartialEqualityComparer.Instance);
        Handler.RunTask(ForEachTask.Create(Resources.RemovingOutdated, digestsToRemove.ToList(), digest =>
        {
            try
            {
                ImplementationStore.Remove(digest);
            }
            catch (NotAdminException ex) when (ZeroInstallInstance.IsLibraryMode)
            {
                Log.Info($"Unable to remove {digest}", ex);
            }
        }));
    }
}
