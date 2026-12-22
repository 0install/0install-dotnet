// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Displays a filterable list of <see cref="AppTile"/>s.
/// </summary>
/// <remarks>Only creates <see cref="AppTileControl"/>s for the tiles currently scrolled into view, so long lists (e.g., catalogs) stay fast.</remarks>
public class AppTileList : Panel
{
    #region Controls
    /// <summary>
    /// Allows the user to search/filter the <see cref="AppTile"/>s.
    /// </summary>
    public SearchBox TextSearch { get; } = new() {PlaceholderText = Resources.Search};

    /// <summary>Allows the user to filter the <see cref="AppTile"/>s by category.</summary>
    private readonly DropDown _comboCategory = new() {ToolTip = Resources.Categories};

    /// <summary>Allows the user to include <see cref="AppTile"/>s for applications that require a terminal, reporting how many are hidden.</summary>
    private readonly CheckBox _checkBoxIncludeTerminal = new() {Text = Resources.IncludeCommandLineApps};

    /// <summary>Holds the controls for filtering other than <see cref="TextSearch"/>.</summary>
    private readonly StackLayout _filterBar;

    /// <summary>Contains <see cref="_canvas"/> and makes it scrollable.</summary>
    private readonly Scrollable _scrollable;

    /// <summary>Holds the <see cref="AppTileControl"/>s at the positions of the tiles they represent.</summary>
    /// <remarks>Its background shows through the gaps between the tiles as separator lines.</remarks>
    private readonly PixelLayout _canvas = new();
    #endregion

    #region Data
    /// <summary>All tiles, in display order.</summary>
    private readonly List<AppTile> _tiles = [];

    /// <summary>Maps interface URIs to <see cref="AppTile"/>s.</summary>
    private readonly Dictionary<FeedUri, AppTile> _tileDictionary = [];

    /// <summary><see cref="AppTile"/>s prepared by <see cref="QueueNewTile"/>, waiting to be added to <see cref="_tiles"/>.</summary>
    private readonly List<AppTile> _appTileQueue = [];

    /// <summary>The tiles that match the current filters, in display order.</summary>
    private List<AppTile> _filteredTiles = [];

    /// <summary>The controls currently showing tiles.</summary>
    private readonly Dictionary<AppTile, AppTileControl> _realized = [];

    /// <summary>Controls that are not showing any tile at the moment, kept for reuse.</summary>
    private readonly Stack<AppTileControl> _pool = new();

    /// <summary>The category currently selected in <see cref="_comboCategory"/>; <c>null</c> for all categories.</summary>
    /// <remarks>Kept separate from <see cref="_comboCategory"/> so that the selection survives rebuilds of its item list.</remarks>
    private string? _selectedCategory;

    /// <summary><c>true</c> while <see cref="UpdateCategories"/> is rebuilding the items in <see cref="_comboCategory"/>.</summary>
    private bool _updatingCategories;
    #endregion

    #region Properties
    /// <summary>
    /// The background color for <see cref="AppTile"/>s.
    /// </summary>
    public Color TileColor { get; set; } = SystemColors.ControlBackground;

    /// <summary>
    /// The color of the lines separating <see cref="AppTile"/>s.
    /// </summary>
    public Color SeparatorColor { get; set; } = SystemColors.Control;

    /// <summary>
    /// Apply operations machine-wide instead of just for the current user.
    /// </summary>
    public bool MachineWide { get; set; }

    /// <summary>
    /// Mention in the status line of each tile that the app is in "My apps". Turn off for the list showing "My apps" itself.
    /// </summary>
    public bool ShowAddedStatus { get; set; } = true;

    private bool _showFilters;

    /// <summary>
    /// Show the filters other than the name/summary search.
    /// </summary>
    public bool ShowFilters
    {
        get => _showFilters;
        set
        {
            _showFilters = value;
            _filterBar.Visible = value;
            UpdateCategories();
            RefilterTiles();
        }
    }

    /// <summary>
    /// The number of tiles that match the current search and category filters, including tiles held back because they need a terminal.
    /// </summary>
    public int MatchCount { get; private set; }

    /// <summary>
    /// Raised after the filters or the tiles have changed and the list has been refiltered.
    /// </summary>
    public event EventHandler? Refiltered;
    #endregion

    #region Constructor
    /// <summary>
    /// Creates a new <see cref="AppTile"/> list.
    /// </summary>
    public AppTileList()
    {
        TextSearch.TextChanged += delegate { RefilterTiles(); };

        _comboCategory.Items.Add(new ListItem {Text = Resources.AllCategories, Key = ""});
        _comboCategory.SelectedIndex = 0;
        _comboCategory.SelectedIndexChanged += delegate
        {
            if (_updatingCategories) return;
            _selectedCategory = string.IsNullOrEmpty(_comboCategory.SelectedKey) ? null : _comboCategory.SelectedKey;
            RefilterTiles();
        };

        // Note: Command-line apps are hidden by default; the hidden count keeps them discoverable
        _checkBoxIncludeTerminal.CheckedChanged += delegate
        {
            UpdateCategories();
            RefilterTiles();
        };

        _filterBar = HorizontalStack(FilterSpacing, _comboCategory, _checkBoxIncludeTerminal);
        _filterBar.HorizontalContentAlignment = HorizontalAlignment.Left;
        _filterBar.Visible = false;
        SizeChanged += delegate { QueueFilterBarLayout(); };

        _scrollable = new()
        {
            Content = VerticalStack(0,
                _canvas,
                new StackLayoutItem(null, expand: true)),
            Border = BorderType.None,
            ExpandContentWidth = true,
            ExpandContentHeight = true
        };
        _scrollable.Scroll += delegate { UpdateRealized(); };
        _scrollable.SizeChanged += delegate { UpdateRealized(); };
        _scrollable.MouseWheel += delegate { QueueUpdateRealized(); };
        _scrollWatcher.Elapsed += delegate
        {
            if (_scrollable.ScrollPosition.Y != _realizedScrollY) UpdateRealized();
        };
        UnLoad += delegate { _scrollWatcher.Stop(); };

        Content = VerticalStack(4,
            TextSearch,
            _filterBar,
            new StackLayoutItem(_scrollable, expand: true));

        LoadComplete += delegate
        {
            _scrollable.BackgroundColor = TileColor;
            _canvas.BackgroundColor = SeparatorColor;
            UpdateRealized();
            _scrollWatcher.Start();
            if (ParentWindow is {} window) window.SizeChanged += delegate { QueueFilterBarLayout(); };
            QueueFilterBarLayout();
        };
    }
    #endregion

    #region Filter bar layout
    private const int FilterSpacing = 8;
    private bool _filterBarLayoutPending;

    /// <summary>
    /// Calls <see cref="UpdateFilterBarLayout"/> once the current layout pass is done.
    /// </summary>
    private void QueueFilterBarLayout()
    {
        if (_filterBarLayoutPending || !Loaded) return;
        _filterBarLayoutPending = true;
        Application.Instance.AsyncInvoke(() =>
        {
            _filterBarLayoutPending = false;
            UpdateFilterBarLayout();
        });
    }

    /// <summary>
    /// Shows the filters side by side if there is enough space, otherwise below each other.
    /// </summary>
    private void UpdateFilterBarLayout()
    {
        if (!_showFilters || ParentWindow?.Content is not {} windowContent) return;

        // Some platforms (e.g., GTK) let controls extend past the edge of the window if their content is too wide, so take that overflow out of the available width
        int overflow = Math.Max(0, (int)Math.Ceiling(windowContent.GetPreferredSize().Width) - windowContent.Width);
        float sideBySideWidth = _comboCategory.GetPreferredSize().Width + FilterSpacing + _checkBoxIncludeTerminal.GetPreferredSize().Width;

        var orientation = (sideBySideWidth <= Width - overflow) ? Orientation.Horizontal : Orientation.Vertical;
        if (_filterBar.Orientation != orientation) _filterBar.Orientation = orientation;
    }
    #endregion

    #region Access
    /// <summary>
    /// Prepares a new <see cref="AppTile"/> to be added to the list. Will be added in bulk when <see cref="AddQueuedTiles"/> is called.
    /// </summary>
    /// <param name="interfaceUri">The interface URI of the application this tile represents.</param>
    /// <param name="appName">The name of the application this tile represents.</param>
    /// <param name="status">Describes whether the application is listed in the <see cref="AppList"/> and if so whether it is integrated.</param>
    /// <exception cref="InvalidOperationException">The list already contains an <see cref="AppTile"/> with the specified <paramref name="interfaceUri"/>.</exception>
    public AppTile QueueNewTile(FeedUri interfaceUri, string appName, AppTileStatus status)
    {
        #region Sanity checks
        if (interfaceUri == null) throw new ArgumentNullException(nameof(interfaceUri));
        if (appName == null) throw new ArgumentNullException(nameof(appName));
        if (_tileDictionary.ContainsKey(interfaceUri)) throw new InvalidOperationException("Duplicate interface URI");
        #endregion

        var tile = new AppTile(interfaceUri, appName, status);
        _appTileQueue.Add(tile);
        _tileDictionary.Add(interfaceUri, tile);
        return tile;
    }

    /// <summary>
    /// Adds all new tiles queued by <see cref="QueueNewTile"/> calls.
    /// </summary>
    public void AddQueuedTiles()
    {
        FlushQueue();
        UpdateCategories();
        RefilterTiles();
    }

    /// <summary>
    /// Moves all tiles queued by <see cref="QueueNewTile"/> calls into <see cref="_tiles"/>.
    /// </summary>
    private void FlushQueue()
    {
        if (_appTileQueue.Count == 0) return;

        foreach (var tile in _appTileQueue)
        {
            tile.FilterDataChanged += OnFilterDataChanged;
            _tiles.Add(tile);
        }
        _appTileQueue.Clear();
    }

    /// <summary>
    /// Retrieves a specific application tile from the list.
    /// </summary>
    /// <param name="interfaceUri">The interface URI of the application the tile to retrieve represents.</param>
    /// <returns>The requested <see cref="AppTile"/>; <c>null</c> if no matching entry was found.</returns>
    public AppTile? GetTile(FeedUri interfaceUri)
        => _tileDictionary.GetValueOrDefault(interfaceUri ?? throw new ArgumentNullException(nameof(interfaceUri)));

    /// <summary>
    /// Retrieves the control currently showing a specific application tile.
    /// </summary>
    /// <param name="interfaceUri">The interface URI of the application the tile represents.</param>
    /// <returns>The control; <c>null</c> if the tile is not currently scrolled into view.</returns>
    public AppTileControl? GetControl(FeedUri interfaceUri)
        => GetTile(interfaceUri) is {} tile && _realized.TryGetValue(tile, out var control)
            ? control
            : null;

    /// <summary>
    /// Removes an application tile from the list. Does nothing if no matching tile can be found.
    /// </summary>
    /// <param name="interfaceUri">The interface URI of the application the tile to remove represents.</param>
    public void RemoveTile(FeedUri interfaceUri)
    {
        if (!_tileDictionary.TryGetValue(interfaceUri ?? throw new ArgumentNullException(nameof(interfaceUri)), out var tile)) return;

        // Flush queue first, to avoid adding the removed tile later
        FlushQueue();

        tile.FilterDataChanged -= OnFilterDataChanged;
        _tiles.Remove(tile);
        _tileDictionary.Remove(interfaceUri);

        // Note: Deliberately does not call UpdateCategories(), since a changed app is represented as a removal
        // followed by an addition and dropping a category in-between would reset the user's selection.
        RefilterTiles();
    }

    /// <summary>
    /// Removes all application tiles from the list.
    /// </summary>
    public void Clear()
    {
        foreach (var tile in _tiles) tile.FilterDataChanged -= OnFilterDataChanged;
        _appTileQueue.Clear();
        _tiles.Clear();
        _tileDictionary.Clear();

        UpdateCategories();
        RefilterTiles();
    }

    /// <summary>
    /// Counts the tiles that match the current search and category filters and an additional <paramref name="predicate"/>.
    /// </summary>
    public int CountMatches(Func<AppTile, bool> predicate)
        => _tiles.Count(tile => IsMatch(tile) && predicate(tile));

    /// <summary>
    /// Scrolls the list by a specified <paramref name="delta"/>.
    /// </summary>
    /// <param name="delta">The number of pixels to scroll up (positive) or down (negative).</param>
    public void PerformScroll(int delta)
        => ScrollTo(_scrollable.ScrollPosition.Y - delta);

    private void ScrollTo(int y)
    {
        int maxY = Math.Max(0, _canvas.Height - _scrollable.VisibleRect.Height);
        _scrollable.ScrollPosition = new(0, Math.Min(Math.Max(y, 0), maxY));

        UpdateRealized();
    }
    #endregion

    #region Keyboard input
    /// <summary>
    /// Handles keyboard input for the list:
    /// redirects typing to <see cref="TextSearch"/>, so that the user can start typing a search without focusing it first.
    /// </summary>
    /// <param name="e">The key event to handle.</param>
    /// <returns><c>true</c> if the key was consumed and must not be passed on to the focused control.</returns>
    public bool HandleKey(KeyEventArgs e)
    {
        #region Sanity checks
        if (e == null) throw new ArgumentNullException(nameof(e));
        #endregion

        switch (e.KeyData)
        {
            case Keys.Escape:
                // Note: Also applies while TextSearch itself is focused
                if (string.IsNullOrEmpty(TextSearch.Text)) return false;
                TextSearch.Text = "";
                TextSearch.Focus();
                return true;
        }

        if (FocusConsumesTypedChars() || e.Control || e.Alt) return false;

        if (e.KeyData == Keys.Backspace)
        {
            if (string.IsNullOrEmpty(TextSearch.Text)) return false;
            TextSearch.Focus();
            TextSearch.Text = TextSearch.Text.Substring(0, TextSearch.Text.Length - 1);
            TextSearch.CaretIndex = TextSearch.Text.Length;
            return true;
        }

        // Note: Whitespace would be useless at the start of a search, but activates buttons and check boxes
        if (!e.IsChar || char.IsControl(e.KeyChar) || char.IsWhiteSpace(e.KeyChar)) return false;

        TextSearch.Focus();
        TextSearch.Text += e.KeyChar;
        TextSearch.CaretIndex = TextSearch.Text.Length;
        return true;
    }

    /// <summary>
    /// Checks whether the control that currently has the keyboard focus handles typed characters itself.
    /// </summary>
    private bool FocusConsumesTypedChars()
        => TextSearch.HasFocus || _comboCategory.HasFocus;
    #endregion

    #region Filtering
    /// <summary>
    /// Checks whether a tile matches the current search and category filters. Ignores <see cref="IsExcludedAsTerminal"/>.
    /// </summary>
    private bool IsMatch(AppTile tile)
        => IsSearchMatch(tile)
        && (_selectedCategory == null || tile.Categories.Contains(_selectedCategory, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Checks whether a tile matches the current search text, ignoring all other filters.
    /// </summary>
    private bool IsSearchMatch(AppTile tile)
    {
        string text = (TextSearch.Text ?? "").Trim();
        return tile.AppName.ContainsIgnoreCase(text) || tile.AppSummary.ContainsIgnoreCase(text);
    }

    /// <summary>
    /// Checks whether a tile is held back by <see cref="_checkBoxIncludeTerminal"/>.
    /// </summary>
    /// <remarks>Kept separate from <see cref="IsMatch"/> so that <see cref="RefilterTiles"/> can count what this hides.</remarks>
    private bool IsExcludedAsTerminal(AppTile tile)
        => _showFilters && _checkBoxIncludeTerminal.Checked != true && tile.NeedsTerminal;

    private bool _refilterPending;

    /// <summary>
    /// Refilters once the current burst of feed data arriving for tiles has been handled.
    /// </summary>
    private void OnFilterDataChanged(object? sender, EventArgs e)
    {
        if (_refilterPending) return;
        _refilterPending = true;
        Application.Instance.AsyncInvoke(() =>
        {
            _refilterPending = false;
            RefilterTiles();
        });
    }

    /// <summary>
    /// Applies the filters to the list of tiles. Should be called after the filters or the tiles were changed.
    /// </summary>
    private void RefilterTiles()
    {
        int hidden = 0;
        var filtered = new List<AppTile>();
        foreach (var tile in _tiles)
        {
            if (!IsMatch(tile)) continue;
            if (IsExcludedAsTerminal(tile)) hidden++;
            else filtered.Add(tile);
        }
        _filteredTiles = filtered;
        MatchCount = filtered.Count + hidden;

        // Report how many tiles the command-line filter is holding back, taking the other filters into account
        _checkBoxIncludeTerminal.Text = (hidden == 0)
            ? Resources.IncludeCommandLineApps
            : $"{Resources.IncludeCommandLineApps} {string.Format(Resources.HiddenCount, hidden)}";
        QueueFilterBarLayout(); // The text may no longer fit next to the drop-down

        _canvas.Height = Math.Max(_filteredTiles.Count * AppTileControl.TileHeight, 1);
        UpdateRealized();

        Refiltered?.Invoke(this, EventArgs.Empty);
    }
    #endregion

    #region Virtualization
    /// <summary>
    /// Calls <see cref="UpdateRealized"/> when the scroll position has changed without an event telling us so.
    /// </summary>
    /// <remarks>
    /// Some platforms (e.g., Windows Forms) only raise <see cref="Scrollable.Scroll"/> when the user drags the scroll bar, not when scrolling with the mouse wheel,
    /// and <see cref="Control.MouseWheel"/> is not raised reliably either (e.g., while another control has the focus).
    /// </remarks>
    private readonly UITimer _scrollWatcher = new() {Interval = 0.03};

    /// <summary>The vertical scroll position <see cref="UpdateRealized"/> last arranged the controls for.</summary>
    private int _realizedScrollY = -1;

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _scrollWatcher.Dispose();
        base.Dispose(disposing);
    }

    private bool _updateRealizedPending;

    /// <summary>
    /// Calls <see cref="UpdateRealized"/> once the current event has been handled.
    /// </summary>
    private void QueueUpdateRealized()
    {
        if (_updateRealizedPending) return;
        _updateRealizedPending = true;
        Application.Instance.AsyncInvoke(() =>
        {
            _updateRealizedPending = false;
            UpdateRealized();
        });
    }

    /// <summary>
    /// Makes sure exactly the tiles scrolled into view have controls showing them, at the right positions.
    /// </summary>
    private void UpdateRealized()
    {
        if (!Loaded) return;

        var visibleRect = _scrollable.VisibleRect;
        int width = visibleRect.Width;
        if (width <= 0) return;
        _realizedScrollY = visibleRect.Top;

        int first = Math.Max(visibleRect.Top / AppTileControl.TileHeight, 0);
        int last = Math.Min(visibleRect.Bottom / AppTileControl.TileHeight, _filteredTiles.Count - 1);

        var needed = new HashSet<AppTile>();
        for (int i = first; i <= last; i++) needed.Add(_filteredTiles[i]);

        // Release controls for tiles that are no longer in view
        foreach (var (tile, control) in _realized.Where(x => !needed.Contains(x.Key)).ToList())
        {
            _realized.Remove(tile);
            control.Bind(null);
            control.Visible = false;
            _pool.Push(control);
        }

        _canvas.SuspendLayout();
        try
        {
            for (int i = first; i <= last; i++)
            {
                var tile = _filteredTiles[i];
                if (!_realized.TryGetValue(tile, out var control))
                {
                    if (_pool.Count == 0)
                    {
                        control = new AppTileControl(MachineWide, ShowAddedStatus) {BackgroundColor = TileColor, ButtonColor = TileColor};
                        _canvas.Add(control, 0, i * AppTileControl.TileHeight);
                    }
                    else control = _pool.Pop();

                    control.Bind(tile);
                    _realized.Add(tile, control);
                }

                control.Size = new(width, AppTileControl.TileHeight - 1); // Leaves a line for the background of the list to show through as a separator
                _canvas.Move(control, 0, i * AppTileControl.TileHeight);
                control.Visible = true;
            }
        }
        finally
        {
            _canvas.ResumeLayout();
        }
    }
    #endregion

    #region Categories
    /// <summary>
    /// Rebuilds the list of categories offered for filtering based on the categories the tiles actually have.
    /// Shows how many tiles each category has, not counting tiles held back by <see cref="_checkBoxIncludeTerminal"/>.
    /// </summary>
    private void UpdateCategories()
    {
        if (!_showFilters) return;

        var shownTiles = _tiles.Where(tile => !IsExcludedAsTerminal(tile)).ToList();
        var entries = shownTiles.SelectMany(tile => tile.Categories.Distinct(StringComparer.OrdinalIgnoreCase))
                                .GroupBy(category => category, StringComparer.OrdinalIgnoreCase)
                                .Select(group => new ListItem {Key = group.Key, Text = WithCount(LocalizeCategory(group.Key), group.Count())})
                                // Sort by the localized name, so the drop-down reads alphabetically to the user
                                .OrderBy(entry => entry.Text, StringComparer.CurrentCultureIgnoreCase)
                                .Prepend(new ListItem {Key = "", Text = WithCount(Resources.AllCategories, shownTiles.Count)})
                                .ToList();

        // Avoid closing an open drop-down and flickering when nothing changed
        if (entries.Select(entry => (entry.Key, entry.Text))
                   .SequenceEqual(_comboCategory.Items.Select(entry => (entry.Key, entry.Text)))) return;

        _updatingCategories = true;
        try
        {
            _comboCategory.Items.Clear();
            foreach (var entry in entries)
                _comboCategory.Items.Add(entry);

            // Drop a selection that no longer exists
            int index = (_selectedCategory == null)
                ? 0
                : entries.FindIndex(entry => StringUtils.EqualsIgnoreCase(entry.Key, _selectedCategory));
            if (index <= 0) _selectedCategory = null;
            _comboCategory.SelectedIndex = Math.Max(index, 0);
        }
        finally
        {
            _updatingCategories = false;
        }
    }

    private static string WithCount(string text, int count)
        => $"{EscapeMnemonic(text)} ({count})";

    private static string EscapeMnemonic(string text)
        => Application.Instance.Platform.IsWinForms ? text.Replace("&", "&&") : text;

    /// <summary>
    /// Returns a localized name for a category, falling back to the raw name for categories that have no translation.
    /// </summary>
    /// <remarks>Categories are free-form, so only the well-known freedesktop.org ones can be translated.</remarks>
    internal static string LocalizeCategory(string category)
        => Resources.ResourceManager.GetString("Category" + category, Resources.Culture) ?? category;
    #endregion
}
