// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Commands.Basic;
using ZeroInstall.Commands.Desktop;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Shows an <see cref="AppTile"/> with buttons for launching, managing, etc..
/// </summary>
/// <remarks><see cref="AppTileList"/> reuses these controls for different <see cref="AppTile"/>s while scrolling.</remarks>
public sealed class AppTileControl : Panel
{
    /// <summary>
    /// The height of each tile, including the line separating it from the next one.
    /// </summary>
    public static int TileHeight => _tileHeight ??= MeasureTileHeight();

    private static int? _tileHeight;

    /// <summary>The smallest <see cref="TileHeight"/>, keeping the tiles from looking cramped on platforms with compact controls.</summary>
    private const int MinTileHeight = 66;

    /// <summary>
    /// Measures the height a tile needs to show all of its elements at once.
    /// </summary>
    private static int MeasureTileHeight()
    {
        var sample = new AppTileControl();
        sample._labelName.Text = sample._labelSummary.Text = sample._labelStatus.Text = "X";
        sample.ButtonRun.Text = sample.ButtonStatus.Text = "X";
        int height = (int)Math.Ceiling(sample.GetPreferredSize().Height);
        sample.Dispose();
        return Math.Max(height + 1, MinTileHeight); // Leaves a line for the background of the list to show through as a separator
    }

    /// <summary>Apply operations machine-wide instead of just for the current user.</summary>
    private readonly bool _machineWide;

    /// <summary>Mention in the status line that the app is in "My apps".</summary>
    private readonly bool _showAddedStatus;

    private readonly ImageView _imageIcon = new() {Size = new(48, 48), Cursor = Cursors.Pointer};
    private readonly Label _labelName = new() {Font = SystemFonts.Bold(11.25f), Cursor = Cursors.Pointer, Wrap = WrapMode.None, Trimming = TextTrimming.CharacterEllipsis};
    private readonly Label _labelSummary = new() {Wrap = WrapMode.None, Trimming = TextTrimming.WordEllipsis};

    /// <summary>Hidden when there is nothing to say.</summary>
    private readonly Label _labelStatus = new() {Wrap = WrapMode.None, Trimming = TextTrimming.CharacterEllipsis, TextColor = SystemColors.DisabledText};

    /// <summary>The menu with all options, shown when right-clicking the tile.</summary>
    private readonly ContextMenu _menu = new();

    /// <summary>The other options for running the app, shown by the arrow of <see cref="ButtonRun"/>.</summary>
    private readonly ContextMenu _menuRun = new();

    /// <summary>The other options for managing the app, shown by the arrow of <see cref="ButtonStatus"/>.</summary>
    private readonly ContextMenu _menuStatus = new();

    /// <summary>
    /// The button for running the app. Opens <see cref="SelectCommandDialog"/> instead for apps that need a terminal.
    /// </summary>
    internal Button ButtonRun { get; } = SplitButton.Create();

    /// <summary>
    /// The button that takes the next step for the app: adding it to "My apps" or integrating it, depending on <see cref="AppTile.Status"/>.
    /// Hidden when there is no next step.
    /// </summary>
    internal Button ButtonStatus { get; } = SplitButton.Create();

    /// <summary>
    /// The tile currently shown; <c>null</c> if none.
    /// </summary>
    public AppTile? Tile { get; private set; }

    /// <summary>
    /// Creates a new application tile control.
    /// </summary>
    /// <param name="machineWide">Apply operations machine-wide instead of just for the current user.</param>
    /// <param name="showAddedStatus">Mention in the status line that the app is in "My apps". Pointless when showing "My apps" itself.</param>
    public AppTileControl(bool machineWide = false, bool showAddedStatus = true)
    {
        _machineWide = machineWide;
        _showAddedStatus = showAddedStatus;

        Padding = new(8, 6, 6, 6);

        _imageIcon.MouseUp += LinkClicked;
        _labelName.MouseUp += LinkClicked;

        ButtonRun.Text = Resources.Run;
        ButtonRun.Click += delegate
        {
            if (Tile != null) RunOrSelectCommand(Tile, ParentWindow);
        };
        ButtonStatus.Height = 22;
        ButtonStatus.Click += async delegate { await TakeStatusActionAsync(); };

        // Note: Items are filled in ahead of time, since Windows Forms does not open menus that are empty when the user right-clicks
        ContextMenu = _imageIcon.ContextMenu = _labelName.ContextMenu = _labelSummary.ContextMenu = _labelStatus.ContextMenu = _menu;
        ButtonRun.ContextMenu = _menuRun;
        ButtonStatus.ContextMenu = _menuStatus;

        Content = new TableLayout
        {
            Spacing = new(8, 0),
            Rows =
            {
                new TableRow(
                    new TableCell(_imageIcon),
                    new TableCell(new TableLayout
                    {
                        Spacing = new(0, 1),
                        Rows =
                        {
                            _labelName,
                            _labelSummary,
                            _labelStatus,
                            new TableRow {ScaleHeight = true}
                        }
                    }, scaleWidth: true),
                    // Note: The status button shares a column with the run button, so both get the same width
                    new TableCell(new TableLayout
                    {
                        Spacing = new(0, 4),
                        Rows = {ButtonRun, ButtonStatus}
                    }))
            }
        };
    }

    /// <summary>
    /// Sets the background color of the buttons explicitly, so that they do not take on the <see cref="Control.BackgroundColor"/> of the tile.
    /// </summary>
    /// <remarks>Windows Forms paints buttons in the background color of their container unless they have one of their own.</remarks>
    public Color ButtonColor
    {
        set
        {
            if (!Platform.IsWinForms) return;
            ButtonRun.BackgroundColor = ButtonStatus.BackgroundColor = value;
        }
    }

    /// <summary>
    /// Shows a different <see cref="AppTile"/> in this control.
    /// </summary>
    /// <param name="tile">The tile to show; <c>null</c> for none.</param>
    public void Bind(AppTile? tile)
    {
        if (Tile == tile) return;

        if (Tile != null) Tile.Changed -= Tile_Changed;
        Tile = tile;
        if (Tile != null) Tile.Changed += Tile_Changed;

        UpdateDisplay();
    }

    private void Tile_Changed(object? sender, EventArgs e) => UpdateDisplay();

    private void UpdateDisplay()
    {
        if (Tile == null) return;

        _labelName.Text = Tile.AppName;
        _labelSummary.Text = Tile.AppSummary;
        _labelSummary.ToolTip = Tile.AppSummary;
        _imageIcon.Image = Tile.Icon;

        string statusText = GetStatus(Tile, _showAddedStatus);
        _labelStatus.Text = statusText;
        _labelStatus.Visible = !string.IsNullOrEmpty(statusText);

        if (GetNextStep(Tile) is (var text, var toolTip))
        {
            ButtonStatus.Text = text;
            ButtonStatus.ToolTip = toolTip;
            ButtonStatus.Enabled = !Tile.IsBusy;
            ButtonStatus.Visible = true;
        }
        else ButtonStatus.Visible = false;

        BuildMenus();
    }

    #region Status
    /// <summary>
    /// Describes the status of an app in a short line of text.
    /// </summary>
    /// <param name="tile">The app to describe.</param>
    /// <param name="showAdded">Mention that the app is in "My apps". Pointless when showing "My apps" itself.</param>
    /// <returns>The text; empty if there is nothing to say.</returns>
    internal static string GetStatus(AppTile tile, bool showAdded = true)
    {
        if (tile.IsBusy) return Resources.Working;

        var parts = new List<string>();
        if (showAdded && tile.Status is AppTileStatus.Added or AppTileStatus.Integrated) parts.Add(Resources.StatusInMyApps);
        if (tile.Status == AppTileStatus.Integrated) parts.Add(Resources.StatusIntegrated);
        if (tile.NeedsTerminal) parts.Add(Resources.StatusCommandLineApp);

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Describes the next step <see cref="ButtonStatus"/> takes for an app: adding it to "My apps" or integrating it into the desktop environment.
    /// </summary>
    /// <returns>The text and tooltip for the button; <c>null</c> if there is no next step.</returns>
    private static (string Text, string ToolTip)? GetNextStep(AppTile tile)
        => tile.Status switch
        {
            AppTileStatus.Candidate => (Resources.AddButton, Resources.MyAppsAdd),
            // Note: The intro (using fake apps) explains integration even when running in portable mode, where desktop integration is not possible
            AppTileStatus.Added when CanIntegrate(tile) => (Resources.IntegrateButton, Resources.Integrate),
            AppTileStatus.Integrated when CanIntegrate(tile) => (Resources.ModifyButton, Resources.ModifyIntegration),
            _ => null
        };

    private static bool CanIntegrate(AppTile tile)
        => !Locations.IsPortable || tile.InterfaceUri.IsFake;
    #endregion

    #region Menus
    /// <summary>
    /// Fills <see cref="_menu"/>, <see cref="_menuRun"/> and <see cref="_menuStatus"/>.
    /// </summary>
    /// <remarks>The menus of the buttons leave out the action the button itself takes.</remarks>
    private void BuildMenus()
    {
        _menu.Items.Clear();
        _menuRun.Items.Clear();
        _menuStatus.Items.Clear();
        if (Tile is not {} tile || tile.InterfaceUri.IsFake) return;

        MenuUtils.AddGroups(_menu.Items, RunItems(tile), StatusItems(tile), InfoItems(tile));
        MenuUtils.AddGroups(_menuRun.Items, RunItems(tile, includeDefault: false), InfoItems(tile));
        MenuUtils.AddGroups(_menuStatus.Items, StatusItems(tile, includeDefault: false));
    }

    /// <summary>Options for running and updating the app.</summary>
    /// <param name="tile">The app.</param>
    /// <param name="includeDefault">Include the option <see cref="ButtonRun"/> takes.</param>
    private IEnumerable<MenuItem> RunItems(AppTile tile, bool includeDefault = true)
    {
        if (!tile.NeedsTerminal && includeDefault) yield return MenuUtils.MenuItem(Resources.Run, () => Run(tile));
        if (tile.HasFeed && (!tile.NeedsTerminal || includeDefault)) yield return MenuUtils.MenuItem(Resources.RunWithOptions, () => SelectCommand(tile, ParentWindow));
        yield return MenuUtils.MenuItem(Resources.Update, () => CommandUtils.Start(Update.Name, tile.InterfaceUri.ToStringRfc()));
    }

    /// <summary>Options for managing the app in "My apps".</summary>
    /// <param name="tile">The app.</param>
    /// <param name="includeDefault">Include the option <see cref="ButtonStatus"/> takes.</param>
    private IEnumerable<MenuItem> StatusItems(AppTile tile, bool includeDefault = true)
    {
        // Another command for the app is still running
        if (tile.IsBusy) yield break;

        switch (tile.Status)
        {
            case AppTileStatus.Added:
                if (!Locations.IsPortable && includeDefault) yield return MenuUtils.MenuItem(Resources.Integrate, () => RunAppCommand(IntegrateApp.Name, tile));
                yield return MenuUtils.MenuItem(Resources.Remove, () => RunAppCommand(RemoveApp.Name, tile));
                break;
            case AppTileStatus.Integrated:
                if (!Locations.IsPortable && includeDefault) yield return MenuUtils.MenuItem(Resources.ModifyIntegration, () => RunAppCommand(IntegrateApp.Name, tile));
                yield return MenuUtils.MenuItem(Resources.Remove, () => RunAppCommand(RemoveApp.Name, tile));
                break;
            default:
                if (includeDefault) yield return MenuUtils.MenuItem(Resources.MyAppsAdd, () => RunAppCommand(AddApp.Name, tile));
                // Note: Integrating an app also adds it to "My apps"
                if (!Locations.IsPortable) yield return MenuUtils.MenuItem(Resources.AddAndIntegrate, () => RunAppCommand(IntegrateApp.Name, tile));
                break;
        }
    }

    /// <summary>Options for finding out more about the app.</summary>
    /// <param name="tile">The app.</param>
    private IEnumerable<MenuItem> InfoItems(AppTile tile)
    {
        yield return MenuUtils.MenuItem(Resources.Details, () => ShowDetails(tile));
        yield return MenuUtils.MenuItem(Resources.CopyUri, () =>
        {
            using var clipboard = new Clipboard();
            clipboard.Text = tile.InterfaceUri.ToStringRfc();
        });
    }
    #endregion

    #region Mouse
    private void LinkClicked(object? sender, MouseEventArgs e)
    {
        if (e.Buttons != MouseButtons.Primary || Tile is not {} tile || sender is not Control control) return;
        if (!new RectangleF(control.Size).Contains(e.Location)) return; // Released outside the link

        // Note: Shows the modal dialog only after the mouse event has been handled.
        // Otherwise the control keeps the mouse capture and receives every later click in the window, reopening the dialog.
        Application.Instance.AsyncInvoke(() => ShowDetails(tile));
    }
    #endregion

    #region Actions
    /// <summary>
    /// Runs an app. Opens <see cref="SelectCommandDialog"/> instead for apps that need a terminal, so the user gets to pass arguments.
    /// </summary>
    /// <param name="tile">The app to run.</param>
    /// <param name="owner">The window to show dialogs on top of.</param>
    private static void RunOrSelectCommand(AppTile tile, Window? owner)
    {
        if (tile.NeedsTerminal) SelectCommand(tile, owner);
        else Run(tile);
    }

    private static void Run(AppTile tile)
    {
        if (tile.InterfaceUri.IsFake) return;
        CommandUtils.Start(Commands.Basic.Run.Name, "--no-wait", tile.InterfaceUri.ToStringRfc());
    }

    private static void SelectCommand(AppTile tile, Window? owner)
    {
        if (tile.InterfaceUri.IsFake) return;
        new SelectCommandDialog(tile.InterfaceUri).Show(owner);
    }

    private void ShowDetails(AppTile tile)
    {
        if (tile.InterfaceUri.IsFake) return;
        new AppDetailsDialog(tile).Show(ParentWindow);
    }

    /// <summary>Apps that <see cref="RunAppCommandAsync"/> is currently running a command for.</summary>
    /// <remarks>Static, because <see cref="AppTileList"/> rebinds controls to other tiles while scrolling and the same app may be shown in more than one list.</remarks>
    private static readonly HashSet<FeedUri> BusyApps = [];

    /// <summary>
    /// Takes the step described by <see cref="GetNextStep"/>.
    /// </summary>
    private async Task TakeStatusActionAsync()
    {
        if (Tile is not {} tile || GetNextStep(tile) == null) return;

        if (tile.Status is AppTileStatus.Added or AppTileStatus.Integrated)
            await RunAppCommandAsync(tile, IntegrateApp.Name);
        else
            await RunAppCommandAsync(tile, AddApp.Name, "--background");
    }

    /// <summary>
    /// Runs a command that changes the <see cref="AppTile.Status"/> of an app.
    /// </summary>
    /// <param name="tile">The app to run the command for.</param>
    /// <param name="args">The command name followed by any options. The app's URI is appended automatically.</param>
    private async Task RunAppCommandAsync(AppTile tile, params string[] args)
    {
        var uri = tile.InterfaceUri;
        if (uri.IsFake || !BusyApps.Add(uri)) return;

        tile.IsBusy = true;
        try
        {
            // The status shown in the tile updates once the command has changed the app list
            await CommandUtils.RunAsync([..args, ..AppArgs(uri)]);
        }
        finally
        {
            BusyApps.Remove(uri);
            tile.IsBusy = false;
        }
    }

    /// <summary>
    /// Starts <see cref="RunAppCommandAsync"/> from a menu item without waiting for it.
    /// </summary>
    private void RunAppCommand(string command, AppTile tile)
        => _ = RunAppCommandAsync(tile, command);

    private string[] AppArgs(FeedUri uri)
        => _machineWide ? ["--machine", uri.ToStringRfc()] : [uri.ToStringRfc()];
    #endregion
}
