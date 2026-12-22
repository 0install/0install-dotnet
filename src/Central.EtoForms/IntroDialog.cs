// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Plays a short animated introduction to Zero Install, using a mock-up of the main window.
/// </summary>
public sealed class IntroDialog : Dialog
{
    private static readonly FeedUri _coolApp = new(FeedUri.FakePrefix + "http://cool_app/");
    private static readonly FeedUri _commonApp = new(FeedUri.FakePrefix + "http://common_app/");
    private static readonly FeedUri _otherApp = new(FeedUri.FakePrefix + "http://other_app/");

    private readonly PixelLayout _root = new();
    private readonly Label _labelVideo = new() {Text = Resources.IntroVideo, Font = SystemFonts.Default(15.75f), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Size = new(352, 204)};
    private readonly TabControl _tabControlApps = new() {Size = new(352, 200), Visible = false};
    private readonly TabPage _tabPageAppList;
    private readonly TabPage _tabPageCatalog;
    private readonly AppTileList _tileListMyApps = new() {ShowAddedStatus = false};
    private readonly AppTileList _tileListCatalog = new();
    private readonly Label _labelSubtitles = new() {Font = SystemFonts.Default(12), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Wrap = WrapMode.Word, Size = new(356, 52), Visible = false};
    private readonly Button _buttonReplay = new() {Text = Resources.PlayAgain, Font = SystemFonts.Default(12), Size = new(166, 34), Visible = false};
    private readonly Button _buttonClose = new() {Text = Resources.Close, Font = SystemFonts.Default(12), Size = new(166, 34), Visible = false};
    private readonly ImageView _arrowMyApps = new() {Image = ImageResources.ArrowDown, Size = new(16, 16), Visible = false};
    private readonly ImageView _arrowSearch = new() {Image = ImageResources.ArrowRight, Size = new(16, 16), Visible = false};

    /// <summary>The red strips currently forming the highlight rectangle.</summary>
    private readonly List<Control> _highlight = [];

    /// <summary>
    /// Creates a new intro dialog.
    /// </summary>
    public IntroDialog()
    {
        Title = Resources.IntroTitle;
        Icon = ImageResources.Icon;

        _tabPageAppList = new() {Text = Resources.TabMyApps, Padding = 3, Content = _tileListMyApps};
        _tabPageCatalog = new() {Text = Resources.TabCatalog, Padding = 3, Content = _tileListCatalog};
        _tabControlApps.Pages.Add(_tabPageAppList);
        _tabControlApps.Pages.Add(_tabPageCatalog);

        _buttonReplay.Click += async delegate { await PlayAsync(); };
        _buttonClose.Click += delegate { Close(); };
        AbortButton = _buttonClose;

        _root.Add(_labelVideo, 12, 12);
        _root.Add(_tabControlApps, 16, 16);
        _root.Add(_labelSubtitles, 12, 219);
        _root.Add(_buttonReplay, 21, 105);
        _root.Add(_buttonClose, 193, 105);
        _root.Add(_arrowMyApps, 28, 0);
        _root.Add(_arrowSearch, 0, 42);
        Content = _root;
        ClientSize = new(380, 275);
        LoadComplete += delegate { ClientSize = new(380, 275); }; // Eto.Forms would otherwise size the window based on the PixelLayout's content

        Shown += async delegate { await PlayAsync(); };
    }

    /// <summary>Signaled when the dialog is closed, to stop the animation.</summary>
    private readonly CancellationTokenSource _cancellationTokenSource = new();

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        _cancellationTokenSource.Cancel();
        base.OnClosed(e);
    }

    private Task Delay(int milliseconds)
        => Task.Delay(milliseconds, _cancellationTokenSource.Token);

    private async Task PlayAsync()
    {
        try
        {
            await PlayScriptAsync();
        }
        catch (OperationCanceledException)
        {}
    }

    private async Task PlayScriptAsync()
    {
        _buttonReplay.Visible = _buttonClose.Visible = false;
        _labelVideo.Visible = true;
        _tabControlApps.Visible = false;
        _tabControlApps.SelectedPage = _tabPageCatalog;
        _tileListCatalog.TextSearch.Text = "";
        _labelSubtitles.Visible = false;

        SetupTiles();

        await PlayWelcomeAsync();
        await PlayCatalogSearchAsync();
        await PlayRunAppAsync();
        await PlayAddAppAsync();
        await PlayMyAppsAsync();
        await PlayIntegrateAppAsync();
        await PlayThanksAsync();

        _tabControlApps.Visible = false;
        _labelVideo.Visible = false;
        _buttonReplay.Visible = _buttonClose.Visible = true;
        _buttonClose.Focus();
    }

    private void SetupTiles()
    {
        _tileListCatalog.Clear();
        QueueNewTile(_tileListCatalog, _coolApp, Resources.IntroCoolApp, Resources.IntroCoolAppSummary);
        QueueNewTile(_tileListCatalog, _commonApp, Resources.IntroCommonApp, Resources.IntroCommonAppSummary);
        QueueNewTile(_tileListCatalog, _otherApp, Resources.IntroOtherApp, Resources.IntroOtherAppSummary);
        _tileListCatalog.AddQueuedTiles();

        _tileListMyApps.Clear();
        QueueNewTile(_tileListMyApps, _coolApp, Resources.IntroCoolApp, Resources.IntroCoolAppSummary, AppTileStatus.Added);
        _tileListMyApps.AddQueuedTiles();
    }

    private static void QueueNewTile(AppTileList list, FeedUri interfaceUri, string name, string summary, AppTileStatus status = AppTileStatus.Candidate)
        => list.QueueNewTile(interfaceUri, name, status)
               .SetFeed(new() {Name = name, Summaries = {summary}})
               .SetIcon(ImageResources.AppIcon);

    private async Task PlayWelcomeAsync()
    {
        await Delay(3000);
        PrintSubtitles(Resources.IntroSubtitlesWelcome);

        await Delay(6000);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayCatalogSearchAsync()
    {
        await Delay(1000);
        PrintSubtitles(Resources.IntroSubtitlesCatalogSearch);

        await Delay(3000);
        _tabControlApps.Visible = true;
        _tabControlApps.SelectedPage = _tabPageCatalog;

        await Delay(2500);
        _arrowSearch.Visible = true;

        await Delay(500);
        _arrowSearch.Visible = false;

        await Delay(500);
        _arrowSearch.Visible = true;

        await Delay(1500);
        await TypeTextAsync(_tileListCatalog.TextSearch, "Cool");
        _arrowSearch.Visible = false;

        await Delay(2000);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayRunAppAsync()
    {
        await Delay(1000);
        PrintSubtitles(Resources.IntroSubtitlesRunApp);

        await Delay(2000);
        await FlashHighlightAsync(_tileListCatalog.GetControl(_coolApp)?.ButtonRun);

        await Delay(4000);
        HideHighlight();

        await Delay(1000);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayAddAppAsync()
    {
        await Delay(2000);
        PrintSubtitles(Resources.IntroSubtitlesAddApp);

        await Delay(4000);
        await FlashHighlightAsync(_tileListCatalog.GetControl(_coolApp)?.ButtonStatus);

        await Delay(2000);
        HideHighlight(); // The button turns into the one for the next step, which comes later
        SetStatus(_tileListCatalog, AppTileStatus.Added);

        await Delay(4000);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayMyAppsAsync()
    {
        await Delay(2000);
        _arrowMyApps.Visible = true;

        await Delay(500);
        _arrowMyApps.Visible = false;

        await Delay(500);
        _arrowMyApps.Visible = true;

        await Delay(1500);
        _tabControlApps.SelectedPage = _tabPageAppList;

        await Delay(1000);
        PrintSubtitles(Resources.IntroSubtitlesMyApps);

        await Delay(4000);
        _arrowMyApps.Visible = false;

        await Delay(1000);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayIntegrateAppAsync()
    {
        await Delay(1000);
        PrintSubtitles(Resources.IntroSubtitlesIntegrateApp);

        await Delay(5000);
        await FlashHighlightAsync(_tileListMyApps.GetControl(_coolApp)?.ButtonStatus);

        await Delay(2000);
        HideHighlight(); // The button goes away once the app is integrated
        SetStatus(_tileListMyApps, AppTileStatus.Integrated);

        await Delay(4500);
        _labelSubtitles.Visible = false;
    }

    private async Task PlayThanksAsync()
    {
        await Delay(2000);
        PrintSubtitles(Resources.IntroSubtitlesThanks);
        await Delay(4000);
    }

    private static void SetStatus(AppTileList list, AppTileStatus status)
    {
        if (list.GetTile(_coolApp) is {} tile) tile.Status = status;
    }

    private void PrintSubtitles(string text)
    {
        _labelSubtitles.Text = text;
        _labelSubtitles.Visible = true;
    }

    private async Task TypeTextAsync(TextBox textBox, string text)
    {
        for (int i = 1; i <= text.Length; i++)
        {
            textBox.Text = text.Substring(0, i);
            textBox.CaretIndex = i;
            await Delay(500);
        }
    }

    /// <summary>
    /// Draws a red rectangle around a control, briefly hides it and shows it again. Remains visible until <see cref="HideHighlight"/>.
    /// </summary>
    /// <param name="target">The control to highlight; <c>null</c> to do nothing (e.g., if the control is not shown).</param>
    private async Task FlashHighlightAsync(Control? target)
    {
        if (target == null) return;

        ShowHighlight(target);
        await Delay(500);
        HideHighlight();
        await Delay(500);
        ShowHighlight(target);
    }

    private void ShowHighlight(Control target)
    {
        const int thickness = 4;
        var location = Point.Round(_root.PointFromScreen(target.PointToScreen(PointF.Empty)));
        var size = target.Size;

        void Place(int x, int y, int width, int height)
        {
            var strip = new Panel {BackgroundColor = Colors.Red, Size = new(width, height)};
            _root.Add(strip, x, y);
            _highlight.Add(strip);
        }

        int left = location.X - thickness / 2, top = location.Y - thickness / 2;
        int width = size.Width + thickness, height = size.Height + thickness;
        HideHighlight();
        Place(left, top, width, thickness);
        Place(left, top + height - thickness, width, thickness);
        Place(left, top, thickness, height);
        Place(left + width - thickness, top, thickness, height);
    }

    private void HideHighlight()
    {
        foreach (var strip in _highlight)
        {
            _root.Remove(strip);
            strip.Dispose();
        }
        _highlight.Clear();
    }
}
