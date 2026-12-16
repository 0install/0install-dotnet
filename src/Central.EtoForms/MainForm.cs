// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using System.Reflection;
using NanoByte.Common.Native;
using ZeroInstall.Commands;
using ZeroInstall.Commands.Basic;
using ZeroInstall.Commands.Desktop;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// The main GUI for Zero Install.
/// </summary>
public sealed class MainForm : Form
{
    #region Variables
    private readonly MinimalTaskHandler _handler;

    /// <summary>Apply operations machine-wide instead of just for the current user.</summary>
    private readonly bool _machineWide;

    /// <summary>Hide everything that lets the user change the configuration or add apps from outside the catalog.</summary>
    private readonly bool _kioskMode;

    /// <summary>Manages <see cref="AppTileList"/>s.</summary>
    private readonly AppTileManagement _tileManagement;
    #endregion

    #region Controls
    private readonly NotificationBar _notificationBar = new();
    private readonly TabControl _tabControlApps = new();
    private readonly TabPage _tabPageAppList;
    private readonly TabPage _tabPageCatalog;
    private readonly AppTileList _tileListMyApps = new() {ShowAddedStatus = false};
    private readonly AppTileList _tileListCatalog = new() {ShowFilters = true};
    private readonly LinkButton _linkMyAppsSuggestion = new() {Visible = false};
    private readonly LinkButton _linkCatalogSuggestion = new() {Visible = false};
    private readonly Button _buttonSync = SplitButton.Create();
    private readonly Button _buttonUpdateAll = SplitButton.Create();
    private readonly Button _buttonRefreshCatalog = new() {Text = Resources.RefreshCatalog, Width = 120};
    private readonly Label _labelLoadingCatalog = new() {Text = Resources.LoadingCatalog, Visible = false, VerticalAlignment = VerticalAlignment.Center};
    private readonly Label _labelLastCatalogError = new() {TextColor = Colors.Red, Visible = false, VerticalAlignment = VerticalAlignment.Center};
    #endregion

    #region Constructor
    /// <summary>
    /// Initializes the main GUI.
    /// </summary>
    /// <param name="machineWide">Apply operations machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">Failed to read a config file.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a configuration file was not permitted.</exception>
    /// <exception cref="InvalidDataException">The config data is damaged.</exception>
    public MainForm(bool machineWide)
    {
        _machineWide = machineWide;

        Title = "Zero Install";
        if (Locations.IsPortable) Title += @" - " + Resources.PortableMode;
        if (machineWide) Title += @" - " + Resources.MachineWideMode;
        Icon = ImageResources.Icon;
        Resizable = true;
        Padding = 6;
        MinimumSize = new(450, 350);
        if (WindowsUtils.IsWindows) BackgroundColor = SystemColors.Control; // Same look as Windows Forms version

        _kioskMode = Config.LoadSafe().KioskMode;
        Menu = BuildMenu();

        _buttonSync.Text = Resources.Sync;
        _buttonSync.Width = 120;
        _buttonSync.Click += buttonSync_Click;
        _buttonSync.Visible = !_kioskMode;
        _buttonSync.ContextMenu = SyncMoreMenu();
        _buttonUpdateAll.Text = Resources.UpdateAll;
        _buttonUpdateAll.Width = 120;
        _buttonUpdateAll.Click += buttonUpdateAll_Click;
        _buttonUpdateAll.ContextMenu = UpdateAllMoreMenu();
        _buttonRefreshCatalog.Click += async delegate { await LoadCatalogAsync(); };
        SetupSearch();

        _tabPageAppList = new()
        {
            Text = Resources.TabMyApps,
            Padding = 4,
            Content = VerticalStack(6,
                new StackLayoutItem(_tileListMyApps, expand: true),
                _linkMyAppsSuggestion,
                ButtonBar(_buttonSync, Spacer, _buttonUpdateAll))
        };
        _tabPageCatalog = new()
        {
            Text = Resources.TabCatalog,
            Padding = 4,
            Content = VerticalStack(6,
                new StackLayoutItem(_tileListCatalog, expand: true),
                _linkCatalogSuggestion,
                ButtonBar(_buttonRefreshCatalog, _labelLoadingCatalog, new StackLayoutItem(_labelLastCatalogError, expand: true)))
        };
        _tabControlApps.Pages.Add(_tabPageAppList);
        _tabControlApps.Pages.Add(_tabPageCatalog);

        Content = VerticalStack(4,
            _notificationBar,
            new StackLayoutItem(_tabControlApps, expand: true));

        this.CenterOnScreen();
        this.SetInitialClientSize(new(524, 512));

        AllowDrop = true;
        DragEnter += MainForm_DragOver;
        DragOver += MainForm_DragOver;
        DragDrop += MainForm_DragDrop;
        KeyDown += MainForm_KeyDown;
        MouseWheel += MainForm_MouseWheel;

        _handler = new(this);
        _tileManagement = new AppTileManagement(_tileListMyApps, _tileListCatalog, _machineWide, _handler);

        SetupTaskbar();
        Shown += MainForm_Shown;
        Closing += MainForm_Closing;
    }

    private static ButtonMenuItem MenuItem([Localizable(true)] string text, EventHandler<EventArgs> onClick)
    {
        var item = new ButtonMenuItem {Text = text};
        item.Click += onClick;
        return item;
    }

    /// <summary>
    /// Builds the menu bar.
    /// </summary>
    private MenuBar BuildMenu()
    {
        var menu = new MenuBar();

        if (Platform.IsMac)
        {
            var menuApps = new ButtonMenuItem {Text = Resources.Apps};
            MenuUtils.AddGroups(menuApps.Items, [MenuItem(Resources.UpdateAll, buttonUpdateAll_Click), ..UpdateAllMoreItems()]);
            menu.Items.Add(menuApps);
        }

        if (Platform.IsMac && !_kioskMode)
        {
            var menuSync = new ButtonMenuItem {Text = Resources.Sync};
            MenuUtils.AddGroups(menuSync.Items, [MenuItem(Resources.Sync, buttonSync_Click)], SyncMoreItems());
            menu.Items.Add(menuSync);
        }

        var menuTools = new ButtonMenuItem {Text = Resources.Tools};
        IEnumerable<MenuItem> optionsGroup = [];
        if (!_kioskMode)
        {
            var itemOptions = MenuItem(Resources.Options, buttonOptions_Click);

            // macOS has a standard place and shortcut for options in the application menu; elsewhere Eto would put them alone in a "File" menu
            if (Platform.IsMac)
            {
                itemOptions.Shortcut = Keys.Application | Keys.Comma;
                menu.ApplicationItems.Add(itemOptions);
            }
            else optionsGroup = [itemOptions];
        }
        MenuUtils.AddGroups(menuTools.Items, optionsGroup, ToolItems());
        menu.Items.Add(menuTools);

        // Use Eto's own help menu, so that the about item ends up in the same menu as the help topics (except on macOS, where it goes in the application menu)
        menu.HelpMenu.Text = Resources.Help;
        MenuUtils.AddGroups(menu.HelpItems, HelpTopicItems());
        menu.AboutItem = MenuItem(Resources.About, delegate { ShowAboutDialog(); });

        return menu;
    }

    /// <summary>
    /// The right-click menu of <see cref="_buttonSync"/>.
    /// </summary>
    private ContextMenu SyncMoreMenu()
    {
        var menu = new ContextMenu();
        MenuUtils.AddGroups(menu.Items, SyncMoreItems());
        return menu;
    }

    /// <summary>
    /// The right-click menu of <see cref="_buttonUpdateAll"/>.
    /// </summary>
    private ContextMenu UpdateAllMoreMenu()
    {
        var menu = new ContextMenu();
        MenuUtils.AddGroups(menu.Items, UpdateAllMoreItems());
        return menu;
    }

    private IEnumerable<MenuItem> ToolItems()
    {
        yield return MenuItem(Resources.StoreManage, delegate { CommandUtils.Start(StoreMan.Name, "manage"); });
        if (_kioskMode) yield break;

        yield return MenuItem(Resources.PortableCreator, delegate { PortableCreatorDialog.Show(this); });
        yield return MenuItem(Resources.CommandLine, buttonCommandLine_Click);
    }

    private IEnumerable<MenuItem> HelpTopicItems()
    {
        yield return MenuItem(Resources.Documentation, delegate { CommandUtils.Open(this, "https://docs.0install.net/"); });
        yield return MenuItem(Resources.Intro, delegate
        {
            using var dialog = new IntroDialog();
            dialog.ShowModal(this);
        });
    }

    private IEnumerable<MenuItem> SyncMoreItems()
    {
        yield return MenuItem(Resources.SyncSetup, buttonSyncSetup_Click);
        yield return MenuItem(Resources.SyncTroubleshoot, buttonSyncTroubleshoot_Click);
    }

    private IEnumerable<MenuItem> UpdateAllMoreItems()
    {
        yield return MenuItem(Resources.UpdateAllClean, buttonUpdateAllClean_Click);
    }
    #endregion

    //--------------------//

    #region Form
    private void SetupTaskbar()
    {
        if (!WindowsUtils.IsWindows7) return;

        if (ZeroInstallInstance.IsIntegrated)
        {
            string exePath = Path.Combine(Locations.InstallBase, "ZeroInstall.exe");
            string commandsExe = Path.Combine(Locations.InstallBase, CommandUtils.ExecutableName + ".exe");
            this.SetWindowAppID("ZeroInstall", exePath.EscapeArgument(), exePath, "Zero Install");
            WindowsTaskbar.AddTaskLinks("ZeroInstall", [
                new WindowsTaskbar.ShellLink(Resources.Sync.Replace("&", ""), commandsExe, SyncApps.Name),
                new WindowsTaskbar.ShellLink(Resources.UpdateAll.Replace("&", ""), commandsExe, UpdateApps.Name),
                new WindowsTaskbar.ShellLink(Resources.StoreManage.Replace("&", ""), commandsExe, StoreMan.Name + " manage")
            ]);
        }
        else this.PreventPinning();
    }

    private void MainForm_Shown(object? sender, EventArgs e)
    {
        if (WindowsUtils.IsWindows) WindowsUtils.RegisterApplicationRestart(_machineWide ? "--restart --machine" : "--restart");

        var config = Config.LoadSafe();

        _tileManagement.UpdateMyApps();
        WatchAppList();

        _tileManagement.LoadCachedCatalog();
        if (config.EffectiveNetworkUse == NetworkLevel.Full)
            _ = LoadCatalogAsync();

        bool firstRun = OnFirstRun();
        if (_tileManagement.IsMyAppsEmpty)
        {
            if (firstRun && !Locations.IsPortable && !_kioskMode)
            {
                using var dialog = new IntroDialog();
                dialog.ShowModal(this);
            }

            // Show catalog automatically if AppList is empty
            _tabControlApps.SelectedPage = _tabPageCatalog;
        }

        if (!ZeroInstallInstance.IsIntegrated && !Locations.IsPortable && !_kioskMode) ShowDeployNotification();
        SelfUpdateCheck();
    }

    /// <summary>
    /// Returns <c>true</c> the first time it is called and then always <c>false</c>.
    /// </summary>
    private static bool OnFirstRun()
    {
        bool firstRun = false;
        try
        {
            string firstRunFlag = Locations.GetSaveConfigPath("0install.net", true, "central", "intro_done");
            if (!File.Exists(firstRunFlag)) firstRun = true;
            FileUtils.Touch(firstRunFlag);
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Failed to first-run flag file", ex);
        }
        #endregion

        return firstRun;
    }

    private void MainForm_Closing(object? sender, CancelEventArgs e)
    {
        if (WindowsUtils.IsWindows) WindowsUtils.UnregisterApplicationRestart();

        Visible = false;
        _handler.Cancel();
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        _appListWatcher?.Dispose();
        _handler.Dispose();
        base.OnClosed(e);
    }
    #endregion

    #region Drag and drop handling
    private void MainForm_DragOver(object? sender, DragEventArgs e)
        => e.Effects = (e.Data.ContainsUris || e.Data.ContainsText) ? DragEffects.Copy : DragEffects.None;

    private async void MainForm_DragDrop(object? sender, DragEventArgs e)
    {
        var targets = e.Data.ContainsUris
            ? (e.Data.Uris ?? []).Select(uri => uri.IsFile ? uri.LocalPath : uri.OriginalString).ToList()
            : e.Data.Text is {Length: > 0} text ? [text] : new List<string>();

        bool added = false;
        foreach (string target in targets)
            added |= await RunAppCommandAsync(AddApp.Name, target) == ExitCode.OK;

        if (added) _tabControlApps.SelectedPage = _tabPageAppList;
    }
    #endregion

    #region Keyboard and mouse handling
    /// <summary>
    /// The <see cref="AppTileList"/> on the currently selected tab.
    /// </summary>
    private AppTileList? ActiveTileList
        => _tabControlApps.SelectedPage == _tabPageAppList
            ? _tileListMyApps
            : _tabControlApps.SelectedPage == _tabPageCatalog
                ? _tileListCatalog
                : null;

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || ActiveTileList is not {} list) return;

        // Enter in the search box adds a feed the user pasted there, rather than running the selected app
        if (e.KeyData == Keys.Enter && list.TextSearch.HasFocus && !_kioskMode && SearchText is var text && IsFeedReference(text))
        {
            _ = AddFromSearchAsync(text);
            e.Handled = true;
        }
        else if (list.HandleKey(e)) e.Handled = true;
    }

    private void MainForm_MouseWheel(object? sender, MouseEventArgs e)
    {
        if (e.Handled || ActiveTileList is not {} list) return;

        // The list scrolls itself while the mouse is over it
        var location = list.PointFromScreen(((Control)sender!).PointToScreen(e.Location));
        if (new RectangleF(list.Size).Contains(location)) return;

        list.PerformScroll((int)(e.Delta.Height * AppTileControl.TileHeight));
        e.Handled = true;
    }
    #endregion

    #region Change notifications
    private bool _updateMyAppsPending;
    private FileSystemWatcher? _appListWatcher;

    /// <summary>
    /// Calls <see cref="OnAppListChanged"/> when another process changes the app list.
    /// </summary>
    private void WatchAppList()
    {
        try
        {
            string path = AppList.GetDefaultPath(_machineWide);
            _appListWatcher = new(Paths.Parent(path), Paths.FileName(path)) {NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size};
            _appListWatcher.Changed += delegate { OnAppListChanged(); };
            _appListWatcher.Created += delegate { OnAppListChanged(); };
            _appListWatcher.Renamed += delegate { OnAppListChanged(); };
            _appListWatcher.Deleted += delegate { OnAppListChanged(); };
            _appListWatcher.EnableRaisingEvents = true;
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            Log.Warn("Unable to watch app list for changes", ex);
        }
        #endregion
    }

    /// <summary>
    /// Reloads "My apps" after another process changed the app list.
    /// </summary>
    /// <remarks>Coalesces bursts of change notifications. Can be called from any thread.</remarks>
    private void OnAppListChanged()
        => Application.Instance.AsyncInvoke(() =>
        {
            if (_updateMyAppsPending) return;
            _updateMyAppsPending = true;
            Application.Instance.AsyncInvoke(() =>
            {
                _updateMyAppsPending = false;
                _tileManagement.UpdateMyApps();
            });
        });
    #endregion

    #region Buttons
    private void buttonSync_Click(object? sender, EventArgs e)
    {
        if (Config.LoadSafe().IsSyncConfigured) _ = RunAppCommandAsync(SyncApps.Name);
        else SyncWizard.Setup(_machineWide, this);
    }

    private void buttonSyncSetup_Click(object? sender, EventArgs e)
    {
        if (Config.LoadSafe().IsSyncConfigured)
        {
            if (!Msg.YesNo(this, Resources.SyncReplaceConfigAsk, MsgSeverity.Warn))
            {
                CommandUtils.Start(Configure.Name, "--tab=sync");
                return;
            }
        }

        SyncWizard.Setup(_machineWide, this);
    }

    private void buttonSyncTroubleshoot_Click(object? sender, EventArgs e)
    {
        if (Config.LoadSafe().IsSyncConfigured) SyncWizard.Troubleshooting(_machineWide, this);
        else Msg.Inform(this, Resources.SyncCompleteSetupFirst, MsgSeverity.Warn);
    }

    private void buttonUpdateAll_Click(object? sender, EventArgs e)
        => _ = RunAppCommandAsync(UpdateApps.Name);

    private void buttonUpdateAllClean_Click(object? sender, EventArgs e)
    {
        if (Msg.OkCancel(this, Resources.UpdateAllCleanWillRemove, MsgSeverity.Warn))
            _ = RunAppCommandAsync(UpdateApps.Name, "--clean");
    }

    private async void buttonOptions_Click(object? sender, EventArgs e)
    {
        if (await CommandUtils.RunAsync(Configure.Name) == ExitCode.OK)
            await LoadCatalogAsync();
    }

    private void buttonCommandLine_Click(object? sender, EventArgs e)
    {
        string hint = string.Format(Resources.CommandLineHint, "0install --help");
        string workingDir = Locations.IsPortable ? Locations.PortableBase : Locations.HomeDir;

        try
        {
            if (WindowsUtils.IsWindows) OpenPowerShell(hint, workingDir);
            else if (UnixUtils.IsMacOSX) OpenMacTerminal(ShellScript(hint, workingDir, loginShell: true));
            else OpenUnixTerminal(ShellScript(hint, workingDir, loginShell: false));
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Msg.Inform(this, ex.Message, MsgSeverity.Error);
        }
        #endregion
    }

    /// <summary>
    /// Opens a PowerShell window with <see cref="Locations.InstallBase"/> in the <c>Path</c>.
    /// </summary>
    private static void OpenPowerShell(string hint, string workingDir)
        => new ProcessStartInfo("powershell.exe", new[] {"-NoExit", "-Command", $"Write-Host \"{hint}\""}.JoinEscapeArguments())
        {
            UseShellExecute = false,
            WorkingDirectory = workingDir,
            Environment =
            {
                ["Path"] = Locations.InstallBase + Path.PathSeparator + Environment.GetEnvironmentVariable("Path")
            }
        }.Start();

    /// <summary>
    /// Builds a POSIX shell script that puts <see cref="Locations.InstallBase"/> in the <c>PATH</c>, prints a hint and then hands over to the user's shell.
    /// </summary>
    private static string ShellScript(string hint, string workingDir, bool loginShell)
        => string.Join("\n", new[]
        {
            $"PATH={Locations.InstallBase.EscapeArgumentPosix()}:\"$PATH\"; export PATH",
            $"cd {workingDir.EscapeArgumentPosix()}",
            $"printf '%s\\n' {hint.EscapeArgumentPosix()}",
            "exec \"${SHELL:-/bin/sh}\"" + (loginShell ? " -l" : "")
        }) + "\n";

    /// <summary>
    /// Runs a shell script in a new window of the app the user chose for opening <c>.command</c> files (Terminal by default).
    /// </summary>
    private static void OpenMacTerminal(string script)
    {
        string path = Path.Combine(Path.GetTempPath(), $"0install-{Guid.NewGuid():N}.command");
        File.WriteAllText(path, "#!/bin/sh\nrm -f -- \"$0\"\n" + script); // The script deletes itself once it runs
        try
        {
            FileUtils.SetExecutable(path, true);
            ProcessUtils.Start("open", path);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>
    /// Runs a shell script in the first terminal emulator that can be found, honoring the <c>TERMINAL</c> environment variable.
    /// </summary>
    /// <exception cref="IOException">No terminal emulator could be started.</exception>
    private static void OpenUnixTerminal(string script)
    {
        string[] command = ["/bin/sh", "-c", script];
        var candidates = new List<(string fileName, string[] args)>();
        if (Environment.GetEnvironmentVariable("TERMINAL") is {Length: > 0} terminal)
            candidates.Add((terminal, ["-e", ..command]));
        candidates.AddRange([
            ("xdg-terminal-exec", command),
            ("x-terminal-emulator", ["-e", ..command]),
            ("gnome-terminal", ["--", ..command]),
            ("ptyxis", ["--", ..command]),
            ("konsole", ["-e", ..command]),
            ("xfce4-terminal", ["-x", ..command]),
            ("xterm", ["-e", ..command])
        ]);

        foreach (var (fileName, args) in candidates)
        {
            try
            {
                ProcessUtils.Start(fileName, args);
                return;
            }
            catch (IOException)
            {
                // Try next candidate
            }
        }

        throw new IOException("No terminal emulator was found.");
    }

    private void ShowAboutDialog()
    {
        using var dialog = new AboutDialog
        {
            Title = Resources.About.Replace("&", ""),
            ProgramName = "Zero Install",
            ProgramDescription = Resources.ZeroInstallDescription,
            Version = ZeroInstallInstance.Version.ToString(),
            Copyright = typeof(MainForm).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright,
            License = Commands.Properties.Resources.LicenseInfo,
            Website = new("https://0install.net/"),
            WebsiteLabel = "0install.net",
            Logo = ImageResources.Icon.WithSize(48, 48)
        };
        dialog.ShowDialog(this);
    }
    #endregion

    //--------------------//

    #region Deploy
    private async void ShowDeployNotification()
    {
        await Task.Delay(1000);
        _notificationBar.ShowMessage(Resources.DeployNotification, () =>
        {
            if (DeployDialog.Show(this) is not {} machineWide) return;

            CommandUtils.Start(machineWide
                ? [Self.Name, Self.Deploy.Name, "--batch", "--restart-central", "--machine"]
                : [Self.Name, Self.Deploy.Name, "--batch", "--restart-central"]);
            Application.Instance.Quit();
        });
    }
    #endregion

    #region Self-update
    private async void SelfUpdateCheck()
    {
        var availableVersion = await Task.Run(ZeroInstallInstance.SilentUpdateCheck);
        if (availableVersion == null) return;

        _notificationBar.ShowMessage(string.Format(Resources.SelfUpdateNotification, availableVersion), () =>
        {
            CommandUtils.Start(Self.Name, Self.Update.Name, "--batch", "--restart-central");
            Application.Instance.Quit();
        });
    }
    #endregion

    #region Catalog
    /// <summary>
    /// Loads the "new applications" catalog in the background and displays it.
    /// </summary>
    private async Task LoadCatalogAsync()
    {
        _buttonRefreshCatalog.Visible = false;
        _labelLoadingCatalog.Visible = true;

        _labelLastCatalogError.Visible = false;
        try
        {
            await _tileManagement.UpdateCatalogAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Failed to update catalog", ex);
            _labelLastCatalogError.Text = ex.Message;
            _labelLastCatalogError.Visible = true;
        }

        _buttonRefreshCatalog.Visible = true;
        _labelLoadingCatalog.Visible = false;
    }
    #endregion

    #region Search
    /// <summary>
    /// Makes the search boxes of both tabs act as one: they share their text and each offers to add a pasted feed URL, show matches on the other tab or search online.
    /// </summary>
    private void SetupSearch()
    {
        if (!_kioskMode) _tileListMyApps.TextSearch.PlaceholderText = _tileListCatalog.TextSearch.PlaceholderText = Resources.SearchOrPasteUrl;

        void ShareText(AppTileList from, AppTileList to)
            => from.TextSearch.TextChanged += delegate
            {
                if (to.TextSearch.Text != from.TextSearch.Text) to.TextSearch.Text = from.TextSearch.Text;
            };
        ShareText(_tileListMyApps, _tileListCatalog);
        ShareText(_tileListCatalog, _tileListMyApps);

        _tileListMyApps.Refiltered += delegate { UpdateSuggestions(); };
        _tileListCatalog.Refiltered += delegate { UpdateSuggestions(); };
        _linkMyAppsSuggestion.Click += linkSuggestion_Click;
        _linkCatalogSuggestion.Click += linkSuggestion_Click;
    }

    /// <summary>
    /// The text the user entered in the search box, shared by both tabs.
    /// </summary>
    private string SearchText => (_tileListCatalog.TextSearch.Text ?? "").Trim();

    /// <summary>
    /// What the user can do with the <see cref="SearchText"/> on a tab besides filtering.
    /// </summary>
    private enum SearchSuggestion
    {
        None,
        AddFeed,
        ShowInCatalog,
        SearchOnline
    }

    private SearchSuggestion GetSuggestion(AppTileList list)
    {
        string text = SearchText;
        if (text.Length == 0) return SearchSuggestion.None;

        if (IsFeedReference(text)) return _kioskMode ? SearchSuggestion.None : SearchSuggestion.AddFeed;
        if (list == _tileListMyApps && CountCatalogOnlyMatches() > 0) return SearchSuggestion.ShowInCatalog;
        if (list.MatchCount == 0 && !_kioskMode) return SearchSuggestion.SearchOnline;
        return SearchSuggestion.None;
    }

    /// <summary>
    /// Counts the apps in the catalog that match the search but are not in "My apps" yet.
    /// </summary>
    private int CountCatalogOnlyMatches()
        => _tileListCatalog.CountMatches(tile => tile.Status == AppTileStatus.Candidate);

    /// <summary>
    /// Shows a link under each list for the <see cref="SearchSuggestion"/> that applies to it.
    /// </summary>
    private void UpdateSuggestions()
    {
        foreach (var (list, link) in new[] {(_tileListMyApps, _linkMyAppsSuggestion), (_tileListCatalog, _linkCatalogSuggestion)})
        {
            var suggestion = GetSuggestion(list);
            link.Text = suggestion switch
            {
                SearchSuggestion.AddFeed => string.Format(Resources.AddFeedFromSearch, SearchText),
                SearchSuggestion.ShowInCatalog => string.Format(Resources.ShowMatchesInCatalog, CountCatalogOnlyMatches()),
                SearchSuggestion.SearchOnline => string.Format(Resources.SearchOnline, SearchText),
                _ => ""
            };
            link.Visible = suggestion != SearchSuggestion.None;
        }
    }

    private async void linkSuggestion_Click(object? sender, EventArgs e)
    {
        var list = (sender == _linkMyAppsSuggestion) ? _tileListMyApps : _tileListCatalog;
        switch (GetSuggestion(list))
        {
            case SearchSuggestion.AddFeed:
                await AddFromSearchAsync(SearchText);
                break;
            case SearchSuggestion.ShowInCatalog:
                _tabControlApps.SelectedPage = _tabPageCatalog;
                break;
            case SearchSuggestion.SearchOnline:
                CommandUtils.Start(Search.Name, SearchText);
                break;
        }
    }

    /// <summary>
    /// Adds a feed the user entered in the search box to "My apps".
    /// </summary>
    private async Task AddFromSearchAsync(string feedReference)
    {
        if (await RunAppCommandAsync(AddApp.Name, feedReference) == ExitCode.OK)
        {
            _tileListCatalog.TextSearch.Text = "";
            _tabControlApps.SelectedPage = _tabPageAppList;
        }
    }

    /// <summary>
    /// Determines whether a text typed by the user is the URL of a feed or the path of an existing local feed file, rather than a search term.
    /// </summary>
    private static bool IsFeedReference(string text)
    {
        if (text.StartsWithIgnoreCase("http://") || text.StartsWithIgnoreCase("https://"))
        {
            try
            {
                _ = new FeedUri(text);
                return true;
            }
            catch (UriFormatException)
            {
                return false;
            }
        }

        try
        {
            return Path.IsPathRooted(text) && File.Exists(text);
        }
        catch (ArgumentException) // Invalid characters in path on .NET Framework
        {
            return false;
        }
    }
    #endregion

    private Task<ExitCode> RunAppCommandAsync(params string[] args)
        => CommandUtils.RunAsync(_machineWide ? [..args, "--machine"] : args);
}
