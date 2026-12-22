// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Services.Solvers;

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Add an application to the <see cref="AppList"/>.
/// </summary>
public class AddApp : AppCommand
{
    public const string Name = "add";
    public const string AltName = "add-app";
    public override string Description => Resources.DescriptionAddApp;
    public override string Usage => "[OPTIONS] [NAME] INTERFACE";
    protected override int AdditionalArgsMax => 2;

    private string? _command;
    private VersionRange? _version;

    /// <inheritdoc/>
    public AddApp(ICommandHandler handler)
        : base(handler)
    {
        Options.Add("no-download", () => Resources.OptionNoDownload, _ => NoDownload = true);
        Options.Add("command=", () => Resources.OptionCommand, command => _command = command);
        Options.Add("version=", () => Resources.OptionVersionRange, (VersionRange range) => _version = range);
    }

    /// <summary>
    /// The window message ID (for use with <see cref="WindowsUtils.BroadcastMessage"/>) that signals that an application that is not listed in the <see cref="Catalog"/> was added.
    /// </summary>
    public static int AddedNonCatalogAppWindowMessageID { get; } = WindowsUtils.IsWindows ? WindowsUtils.RegisterWindowMessage("ZeroInstall.Commands.AddedNonCatalogApp") : 0;

    /// <inheritdoc/>
    public override void Parse(IReadOnlyList<string> args)
    {
        base.Parse(args);

        if (_command != null && AdditionalArgs.Count < 2)
            throw new OptionException(string.Format(Resources.NoAddCommandWithoutAlias, "--command"), "command");
    }

    /// <inheritdoc/>
    protected override IEnumerable<string> BackgroundDownloadArgs
        => _version == null ? [] : ["--version", _version.ToString()];

    /// <inheritdoc/>
    protected override ExitCode ExecuteHelper()
    {
        try
        {
            AppEntry appEntry;
            if (AdditionalArgs is [var name, _])
                appEntry = AddNamedApp(name);
            else
            {
                appEntry = GetAppEntry(IntegrationManager, ref InterfaceUri);
                if (_version != null) SetVersion(appEntry, _version);
            }

            var catalog = CatalogManager.TryGetCached() ?? new();
            if (WindowsUtils.IsWindows && !catalog.ContainsFeed(appEntry.EffectiveRequirements.InterfaceUri))
                WindowsUtils.BroadcastMessage(AddedNonCatalogAppWindowMessageID); // Notify Zero Install GUIs of changes

            return ExitCode.OK;
        }
        #region Error handling
        catch (InvalidOperationException ex)
            // WebException and ConflictException are subclasses of InvalidOperationException but we don't want to catch them here
            when (ex is not (WebException or ConflictException))
        { // Application already in AppList
            Handler.OutputLow(Resources.DesktopIntegration, ex.Message);
            return ExitCode.NoChanges;
        }
        #endregion
    }

    /// <summary>
    /// Adds a named app with its own <see cref="Requirements"/> and creates an alias with the same name for it.
    /// Updates the <see cref="Requirements"/> if a named app with the same name and interface already exists.
    /// </summary>
    /// <param name="name">The pet-name for the app.</param>
    private AppEntry AddNamedApp(string name)
    {
        SafeName.Validate(name);
        if (InterfaceUri.IsPetName)
        {
            // The short name originally used to add a named app may now resolve to the app itself
            InterfaceUri = StringUtils.EqualsIgnoreCase(InterfaceUri.PetName, name) && IntegrationManager.AppList.GetEntry(name) is {} namedApp
                ? namedApp.EffectiveRequirements.InterfaceUri
                : throw new UriFormatException(string.Format(Resources.NamedAppAsTarget, InterfaceUri.PetName));
        }
        EnsureIsDeployed(); // Required for creating the alias, so check before modifying anything

        EnsureAllowed(InterfaceUri);
        var originalUri = InterfaceUri;
        var target = GetTarget(ref InterfaceUri, out bool replaced);

        if (IntegrationManager.AppList.GetEntry(name) is {} existingEntry)
        {
            bool migrate = replaced && existingEntry.EffectiveRequirements.InterfaceUri == originalUri;
            if (migrate) ReplaceFeed(IntegrationManager, existingEntry, target);

            if (existingEntry.EffectiveRequirements.InterfaceUri == target.Uri
             && (TryUpdateNamedApp(existingEntry, target.Feed) || migrate))
            {
                BackgroundDownload(existingEntry.InterfaceUri);
                return existingEntry;
            }
        }

        var requirements = new Requirements {InterfaceUri = target.Uri, Command = _command};
        if (_version != null) requirements.Versions = _version;

        // Older versions created an alias instead of a named app
        if (IntegrationManager.AppList.FindAppAlias(name) is var (oldAlias, oldEntry)
         && (oldEntry.InterfaceUri == target.Uri || oldEntry.InterfaceUri == originalUri))
        {
            requirements.Command ??= oldAlias.Command;
            IntegrationManager.RemoveAccessPoints(oldEntry, [oldAlias]);
        }

        var appEntry = IntegrationManager.AddApp(name, requirements, target.Feed);
        CreateAlias(appEntry, name);
        BackgroundDownload(appEntry.InterfaceUri);
        return appEntry;
    }

    /// <summary>
    /// Applies command-line options to the <see cref="Requirements"/> of an existing named app and restores its alias if it is missing. Leaves requirements that were not specified on the command-line unchanged.
    /// </summary>
    /// <returns><c>true</c> if anything was changed; <c>false</c> if the app was already up-to-date.</returns>
    private bool TryUpdateNamedApp(AppEntry appEntry, Feed feed)
    {
        if (appEntry is not {PetName: {} petName, Requirements: {} requirements}) return false;

        bool newCommand = _command != null && _command != requirements.Command;
        bool newVersion = _version != null && !_version.Equals(requirements.Versions);
        if (newCommand || newVersion)
        {
            if (newCommand) requirements.Command = _command;
            if (newVersion) requirements.Versions = _version;
            IntegrationManager.UpdateApp(appEntry, feed, requirements);
        }

        bool missingAlias = !(appEntry.AccessPoints?.Entries.OfType<AppAlias>().Any(x => StringUtils.EqualsIgnoreCase(x.Name, petName)) ?? false);
        if (missingAlias) CreateAlias(appEntry, petName);

        return newCommand || newVersion || missingAlias;
    }

    /// <summary>
    /// Restricts the versions of an existing app. Updates the <see cref="Requirements"/> of named apps and pins the version of the feed otherwise.
    /// </summary>
    private void SetVersion(AppEntry appEntry, VersionRange versions)
    {
        if (appEntry is {PetName: not null, Requirements: {} requirements})
        {
            requirements.Versions = versions;
            IntegrationManager.UpdateApp(appEntry, FeedManager[requirements.InterfaceUri], requirements);
        }
        else PinVersion(versions);
    }

    /// <summary>
    /// Selects a specific version of the application and marks it as preferred for future runs.
    /// </summary>
    /// <exception cref="SolverException">The <see cref="ISolver"/> was unable to find an implementation matching <paramref name="versions"/>.</exception>
    private void PinVersion(VersionRange versions)
    {
        PinUtils.Unpin(InterfaceUri);
        SelectionCandidateProvider.Clear(); // Clear cache to pick up the preference changes

        PinUtils.Pin(
            Solver.Solve(new() {InterfaceUri = InterfaceUri, Versions = versions})
                  .MainImplementation);
    }
}
