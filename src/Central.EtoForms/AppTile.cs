// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// An application shown in an <see cref="AppTileList"/>.
/// </summary>
/// <remarks>
/// <see cref="AppTileList"/> only creates <see cref="AppTileControl"/>s for the tiles that are currently scrolled into view and binds them to these objects.
/// Only access this on the GUI thread.
/// </remarks>
public sealed class AppTile
{
    /// <summary>
    /// The interface URI of the application this tile represents.
    /// </summary>
    public FeedUri InterfaceUri { get; }

    /// <summary>
    /// The name of the application this tile represents.
    /// </summary>
    public string AppName { get; }

    /// <summary>
    /// A summary of the application this tile represents.
    /// </summary>
    public string AppSummary { get; private set; } = "";

    /// <summary>
    /// The categories the application this tile represents belongs to.
    /// </summary>
    public IReadOnlyCollection<string> Categories { get; private set; } = [];

    /// <summary>
    /// Indicates whether the application this tile represents requires a terminal to run.
    /// </summary>
    public bool NeedsTerminal { get; private set; }

    /// <summary>
    /// The feed passed to <see cref="SetFeed"/>; <c>null</c> if it has not been loaded yet.
    /// </summary>
    /// <remarks>For catalog entries this is the abbreviated version of the feed stored in the catalog.</remarks>
    public Feed? Feed { get; private set; }

    /// <summary>
    /// Indicates whether <see cref="SetFeed"/> has been called, so that options depending on the feed (e.g., "Run with options") can be offered.
    /// </summary>
    public bool HasFeed => Feed != null;

    /// <summary>
    /// The icon of the application; <c>null</c> if it has not been loaded yet.
    /// </summary>
    public Image? Icon { get; private set; }

    private AppTileStatus _status;

    /// <summary>
    /// Describes whether the application is listed in the <see cref="AppList"/> and if so whether it is integrated.
    /// </summary>
    public AppTileStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            OnChanged();
        }
    }

    private bool _isBusy;

    /// <summary>
    /// Indicates whether a command changing the <see cref="Status"/> is currently running for the application.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            _isBusy = value;
            OnChanged();
        }
    }

    /// <summary>
    /// Raised when any of the displayed properties changes.
    /// </summary>
    public event EventHandler? Changed;

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Raised when properties that <see cref="AppTileList"/> filters by change.
    /// </summary>
    internal event EventHandler? FilterDataChanged;

    /// <summary>
    /// Creates a new application tile.
    /// </summary>
    /// <param name="interfaceUri">The interface URI of the application this tile represents.</param>
    /// <param name="appName">The name of the application this tile represents.</param>
    /// <param name="status">Describes whether the application is listed in the <see cref="AppList"/> and if so whether it is integrated.</param>
    public AppTile(FeedUri interfaceUri, string appName, AppTileStatus status)
    {
        InterfaceUri = interfaceUri ?? throw new ArgumentNullException(nameof(interfaceUri));
        AppName = appName ?? throw new ArgumentNullException(nameof(appName));
        _status = status;
    }

    /// <summary>
    /// Sets the <see cref="Feed"/> from which the tile extracts relevant application metadata such as summaries.
    /// Should only be called once.
    /// </summary>
    public AppTile SetFeed(Feed? feed)
    {
        if (feed == null) return this;

        Feed = feed;
        AppSummary = feed.Summaries.GetBestLanguage(CultureInfo.CurrentUICulture) ?? "";
        Categories = feed.Categories.Select(x => x.Name).WhereNotNull().ToList();
        NeedsTerminal = feed.NeedsTerminal;
        OnChanged();
        FilterDataChanged?.Invoke(this, EventArgs.Empty);
        return this;
    }

    /// <summary>
    /// Sets the icon to show on the tile.
    /// </summary>
    public AppTile SetIcon(Image icon)
    {
        Icon = icon ?? throw new ArgumentNullException(nameof(icon));
        OnChanged();
        return this;
    }

    /// <inheritdoc/>
    public override string ToString() => AppName;
}
