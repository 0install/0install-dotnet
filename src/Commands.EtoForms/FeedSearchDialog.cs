// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Commands.Basic;
using ZeroInstall.Commands.Desktop;
using ZeroInstall.Store.Configuration;
using ZeroInstall.Store.Feeds;

namespace ZeroInstall.Commands.EtoForms;

/// <summary>
/// Displays the results of a feed search to the user and allows them to perform additional searches.
/// </summary>
public sealed class FeedSearchDialog : Form
{
    private readonly TextBox _textKeywords = new() {PlaceholderText = Resources.Keywords};
    private readonly GridView _dataGrid = new() {GridLines = GridLines.Horizontal, BackgroundColor = SystemColors.ControlBackground};
    private readonly GridColumn _columnUri;
    private readonly ContextMenu _contextMenu;

    /// <summary>
    /// Creates a new feed search dialog.
    /// </summary>
    /// <param name="keywords">The keywords that were searched for.</param>
    /// <param name="results">The results of the search.</param>
    public FeedSearchDialog(string? keywords, IEnumerable<SearchResult> results)
    {
        Title = Resources.FeedSearchTitle;
        if (Locations.IsPortable) Title += @" - " + Commands.Properties.Resources.PortableMode;
        Padding = 10;
        Resizable = true;
        MinimumSize = new(400, 250);
        this.SetInitialClientSize(new(760, 420));
        this.PreventPinningIfNotIntegrated();

        _textKeywords.Text = keywords ?? "";
        _textKeywords.TextChanged += textKeywords_TextChanged;

        _dataGrid.Columns.Add(_columnUri = TextColumn(Resources.ColumnUri, x => x.Uri.ToStringRfc()));
        _dataGrid.Columns.Add(TextColumn(Resources.ColumnName, x => x.Name));
        _dataGrid.Columns.Add(TextColumn(Resources.ColumnScore, x => x.Score.ToString(CultureInfo.CurrentCulture)));
        _dataGrid.Columns.Add(TextColumn(Resources.ColumnSummary, x => x.Summary, expand: true));
        _dataGrid.Columns.Add(TextColumn(Resources.ColumnCategories, x => x.CategoriesString));
        _dataGrid.DataStore = results.ToList();

        _contextMenu = new(
            new ButtonMenuItem(buttonRun_Click) {Text = Resources.Run},
            new SeparatorMenuItem(),
            new ButtonMenuItem(buttonAdd_Click) {Text = Resources.AddToMyApps},
            new ButtonMenuItem(buttonIntegrate_Click) {Text = Resources.SetupIntegration},
            new SeparatorMenuItem(),
            new ButtonMenuItem(buttonDetails_Click) {Text = Resources.Details});
        _contextMenu.Opening += contextMenu_Opening;
        _dataGrid.ContextMenu = _contextMenu;
        _dataGrid.CellClick += dataGrid_CellClick;
        _dataGrid.CellFormatting += dataGrid_CellFormatting;

        Content = new TableLayout
        {
            Spacing = new(0, 8),
            Rows =
            {
                WrappedLabel(Resources.FeedSearchInfo),
                _textKeywords,
                new TableRow(_dataGrid) {ScaleHeight = true}
            }
        };
        Maximizable = Minimizable = true; // Set after Content to avoid flickering
    }

    private static GridColumn TextColumn(string headerText, Func<SearchResult, string?> getValue, bool expand = false)
        => ControlFactory.TextColumn(headerText, getValue, expand: expand);

    private async void textKeywords_TextChanged(object? sender, EventArgs e)
    {
        var cancellationToken = PreventConcurrentRequests();
        string keywords = _textKeywords.Text;

        try
        {
            await Task.Delay(200, cancellationToken);
            var results = await Task.Run(() => SearchResults.Query(Config.Load(), keywords), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested(); // Keywords may have changed while the query was running

            _dataGrid.DataStore = results;
            _textKeywords.TextColor = SystemColors.ControlText;
            _textKeywords.ToolTip = null;
        }
        catch (OperationCanceledException)
        {}
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            Log.Debug("Outdated search query failed", ex);
        }
        catch (Exception ex)
        {
            _textKeywords.TextColor = Colors.Red;
            _textKeywords.ToolTip = ex.Message;
        }
    }

    private CancellationTokenSource _cts = new();

    private CancellationToken PreventConcurrentRequests()
    {
        _cts.Cancel();
        _cts = new();
        return _cts.Token;
    }

    private Font? _linkFont;

    /// <summary>
    /// Makes the URI column look like links, to indicate it can be clicked.
    /// </summary>
    private void dataGrid_CellFormatting(object? sender, GridCellFormatEventArgs e)
    {
        if (e.Column != _columnUri) return;

        e.ForegroundColor = SystemColors.LinkText;
        if (e.Font is {} font)
            e.Font = _linkFont ??= new(font.Family, font.Size, font.FontStyle, FontDecoration.Underline);
    }

    /// <summary>
    /// Selects the row the context menu was opened on, since right-clicking does not select rows on all platforms (e.g., the Windows Forms backend).
    /// </summary>
    private void contextMenu_Opening(object? sender, EventArgs e)
    {
        var location = _dataGrid.PointFromScreen(Mouse.Position);
        if (_dataGrid.GetCellAt(location) is {RowIndex: >= 0 and var row} && row != _dataGrid.SelectedRow)
            _dataGrid.SelectedRow = row;
    }

    private void dataGrid_CellClick(object? sender, GridCellMouseEventArgs e)
    {
        if (e.GridColumn == _columnUri && e.Row >= 0 && e.Buttons == MouseButtons.Primary)
        {
            _dataGrid.SelectedRow = e.Row;
            _contextMenu.Show(_dataGrid);
        }
    }

    private void buttonRun_Click(object? sender, EventArgs e)
    {
        if (_dataGrid.SelectedItem is not SearchResult result) return;

        CommandUtils.Start(Run.Name, "--no-wait", result.Uri.ToStringRfc());
    }

    private void buttonAdd_Click(object? sender, EventArgs e)
    {
        if (_dataGrid.SelectedItem is not SearchResult result) return;

        CommandUtils.Start(AddApp.Name, result.Uri.ToStringRfc());
    }

    private void buttonIntegrate_Click(object? sender, EventArgs e)
    {
        if (_dataGrid.SelectedItem is not SearchResult result) return;

        CommandUtils.Start(IntegrateApp.Name, result.Uri.ToStringRfc());
    }

    private void buttonDetails_Click(object? sender, EventArgs e)
    {
        if (_dataGrid.SelectedItem is not SearchResult result) return;

        CommandUtils.Open(this, result.Uri.ToStringRfc());
    }
}
