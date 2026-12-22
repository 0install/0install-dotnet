// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Shows information about an app, such as its description and homepage.
/// </summary>
internal sealed class AppDetailsDialog : Form
{
    private readonly AppTile _tile;

    private readonly ImageView _imageIcon = new() {Size = new(48, 48)};
    private readonly Label _labelName = new() {Font = SystemFonts.Bold(14), Wrap = WrapMode.None, Trimming = TextTrimming.CharacterEllipsis};
    private readonly Label _labelSummary = WrappedLabel("");
    private readonly Label _labelStatus = new() {TextColor = SystemColors.DisabledText};
    private readonly TextArea _textDescription = new() {ReadOnly = true, Wrap = true, Border = BorderType.None};

    /// <summary>
    /// Creates a new details dialog.
    /// </summary>
    /// <param name="tile">The app to show.</param>
    public AppDetailsDialog(AppTile tile)
    {
        _tile = tile;

        Title = tile.AppName;
        Icon = ImageResources.Icon;
        Padding = 10;
        ShowInTaskbar = false;
        Maximizable = Minimizable = false;
        MinimumSize = new(380, 240);

        KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.Escape) return;
            e.Handled = true;
            Close();
        };

        Content = VerticalStack(10,
            new TableLayout
            {
                Spacing = new(10, 2),
                Rows =
                {
                    new TableRow(
                        new TableCell(_imageIcon),
                        new TableCell(new TableLayout
                        {
                            Spacing = new(0, 2),
                            Rows =
                            {
                                _labelName,
                                _labelSummary,
                                _labelStatus
                            }
                        }, scaleWidth: true))
                }
            },
            new StackLayoutItem(_textDescription, expand: true),
            BuildInfoTable());

        this.SetInitialClientSize(new(460, 300));
        UpdateDisplay();

        _tile.Changed += Tile_Changed;
    }

    /// <summary>
    /// Shows the dialog non-modally.
    /// </summary>
    /// <param name="owner">The window to show the dialog on top of; <c>null</c> to show it on its own (with a taskbar button).</param>
    public void Show(Window owner)
    {
        Owner = owner;
        Show();
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        _tile.Changed -= Tile_Changed;
        base.OnClosed(e);
    }

    private void Tile_Changed(object? sender, EventArgs e) => UpdateDisplay();

    private void UpdateDisplay()
    {
        _imageIcon.Image = _tile.Icon ?? ImageResources.AppIcon;
        _labelName.Text = _tile.AppName;
        _labelSummary.Text = _tile.AppSummary;
        _textDescription.Text =_tile.Feed?.Descriptions.GetBestLanguage(CultureInfo.CurrentUICulture)?.Trim() ?? "";

        _labelStatus.Text = AppTileControl.GetStatus(_tile);
    }

    /// <summary>
    /// Builds a table listing the categories, homepage and feed URL of the app.
    /// </summary>
    private TableLayout BuildInfoTable()
    {
        var table = new TableLayout {Spacing = new(8, 4)};

        void AddRow(string label, Control value)
            => table.Rows.Add(new TableRow(FieldLabel(label), new TableCell(value, scaleWidth: true)));

        LinkButton Link(string target)
        {
            var link = new LinkButton {Text = target, Trimming = TextTrimming.CharacterEllipsis, ToolTip = target};
            link.Click += delegate { CommandUtils.Open(this, target); };
            return link;
        }

        if (_tile.Categories.Count != 0)
            AddRow(Resources.CategoriesLabel, new Label {Text = string.Join(", ", _tile.Categories.Select(AppTileList.LocalizeCategory)), Wrap = WrapMode.None, Trimming = TextTrimming.WordEllipsis});
        if (_tile.Feed?.Homepage is {} homepage)
            AddRow(Resources.HomepageLabel, Link(homepage.OriginalString));
        AddRow(Resources.FeedLabel, Link(_tile.InterfaceUri.OriginalString));

        return table;
    }
}
