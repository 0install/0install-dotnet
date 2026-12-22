// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;
using ZeroInstall.Model.Capabilities;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Remove an application from the <see cref="AppList"/> and undoes any desktop environment integration.
/// </summary>
public class RemoveApp(ICommandHandler handler) : AppCommand(handler)
{
    public const string Name = "remove";
    public const string AltName = "remove-app";
    public const string AltName2 = "destory";
    public override string Description => Resources.DescriptionRemoveApp;
    public override string Usage => "[OPTIONS] (ALIAS|INTERFACE)";

    /// <inheritdoc/>
    protected override bool RemoveOnly => true;

    /// <inheritdoc/>
    protected override ExitCode ExecuteHelper()
    {
        if (IntegrationManager.AppList.GetEntry(InterfaceUri) is not {} appEntry)
        {
            WarnAppNotFound();
            return ExitCode.NoChanges;
        }

        if (appEntry.AccessPoints != null)
            EnsureIsDeployed();

        if (IntegrationManager.AppList.GetAppsSharingFeed(appEntry).FirstOrDefault() is {} otherApp)
            Log.Info($"Skipped remove hooks for {InterfaceUri} because its feed is still used by {otherApp.InterfaceUri}");
        else
        {
            foreach (var hook in appEntry.CapabilityLists.CompatibleCapabilities().OfType<RemoveHook>())
                RunRemoveHook(appEntry, hook);
        }

        IntegrationManager.RemoveApp(appEntry);

        // Named apps store version restrictions in their requirements and may share their feed with other apps
        if (appEntry.PetName == null) PinUtils.Unpin(InterfaceUri);

        if (ZeroInstallInstance.IsLibraryMode
         && AppList.IsEmpty()
         && (!ZeroInstallInstance.IsMachineWide || AppList.IsEmpty(machineWide: true)))
        {
            Log.Info("Last app removed, auto-removing library mode Zero Install instance");
            StartCommandBackground(Self.Name, Self.Remove.Name, "--batch");
        }

        return ExitCode.OK;
    }

    /// <summary>
    /// Runs a remove <paramref name="hook"/> if the app is already cached.
    /// </summary>
    private void RunRemoveHook(AppEntry appEntry, RemoveHook hook)
    {
        if (Handler.Verbosity == Verbosity.Batch)
        {
            Log.Info($"Skipped remove hook {hook.ID} for {InterfaceUri} because running in batch mode");
            return;
        }

        Log.Debug($"Solving remove hook {hook.ID} for {InterfaceUri}");
        if (TrySolveOffline(appEntry.EffectiveRequirements with {Command = hook.Command}) is {} selections)
        {
            Executor.Inject(selections)
                    .AddArguments(hook.Arguments.Select(x => x.Value).ToArray())
                    .Start()
                   ?.WaitForExitCode(); // Log the exit code but continue regardless of its value
        }
        else Log.Info($"Skipped remove hook {hook.ID} for {InterfaceUri} because the app is not cached");
    }
}
