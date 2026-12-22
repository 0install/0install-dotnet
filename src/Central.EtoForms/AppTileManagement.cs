// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Dispatch;
using NanoByte.Common.Threading;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Services;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Store.Icons;
using ZeroInstall.Store.Trust;
using Icon = ZeroInstall.Model.Icon;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Keeps <see cref="AppTileList"/>s in sync with <see cref="AppList"/>s and <see cref="Catalog"/>s.
/// </summary>
/// <remarks>Only call methods on the GUI thread.</remarks>
public class AppTileManagement
{
    private readonly bool _machineWide;

    /// <summary>
    /// Creates a new tile manager.
    /// </summary>
    /// <param name="tileListMyApps">The <see cref="AppTileList"/> used to represent the "my apps" <see cref="AppList"/>.</param>
    /// <param name="tileListCatalog">The <see cref="AppTileList"/> used to represent the merged <see cref="Catalog"/>.</param>
    /// <param name="machineWide">Apply operations machine-wide instead of just for the current user.</param>
    /// <param name="handler">A callback object used when the user needs to be asked questions or informed about download and IO tasks.</param>
    public AppTileManagement(AppTileList tileListMyApps, AppTileList tileListCatalog, bool machineWide, ITaskHandler handler)
    {
        _handler = handler;
        _tileListMyApps = tileListMyApps;
        _tileListCatalog = tileListCatalog;
        _tileListMyApps.MachineWide = _tileListCatalog.MachineWide = _machineWide = machineWide;

        _iconUpdateQueue = new(handler.CancellationToken);

        LoadServices();
    }

    private readonly ITaskHandler _handler;

    /// <summary>
    /// Creates new service instances, to pick up any changes made to the configuration by other processes.
    /// </summary>
    [MemberNotNull(nameof(_feedManager), nameof(_catalogManager), nameof(_iconStore))]
    private void LoadServices()
    {
        var services = new ServiceProvider(_handler);
        _feedManager = services.FeedManager;
        _catalogManager = services.CatalogManager;
        _iconStore = IconStores.Cache(services.Config, services.Handler);
    }

    private readonly AppTileList _tileListMyApps;
    private IFeedManager _feedManager;
    private AppList _appList = new();

    /// <summary>
    /// Indicates whether the <see cref="AppList"/> currently contains no elements.
    /// </summary>
    public bool IsMyAppsEmpty => _appList.Entries is [];

    /// <summary>
    /// Loads the current <see cref="AppList"/> from the disk and updates the "My Apps" <see cref="AppTileList"/>.
    /// </summary>
    public async void UpdateMyApps()
    {
        var newAppList = AppList.LoadSafe(_machineWide);
        var newTiles = new List<AppTile>();

        // Update the displayed AppList based on changes detected between the current and the new AppList
        Merge.TwoWay(
            theirs: newAppList.Entries,
            mine: _appList.Entries,
            added: entry =>
            {
                try
                {
                    var status = (entry.AccessPoints == null) ? AppTileStatus.Added : AppTileStatus.Integrated;
                    var tile = _tileListMyApps.QueueNewTile(entry.InterfaceUri, entry.Name, status);
                    newTiles.Add(tile);

                    // Update "added" status of tile in catalog list
                    if (_tileListCatalog.GetTile(entry.InterfaceUri) is {} catalogTile)
                        catalogTile.Status = tile.Status;
                }
                #region Error handling
                catch (KeyNotFoundException)
                {
                    Log.Warn(string.Format(Resources.UnableToLoadFeedForApp, entry.InterfaceUri));
                }
                catch (InvalidOperationException)
                {
                    Log.Warn(string.Format(Resources.IgnoringDuplicateAppListEntry, entry.InterfaceUri));
                }
                #endregion
            },
            removed: entry =>
            {
                _tileListMyApps.RemoveTile(entry.InterfaceUri);

                // Update "added" status of tile in catalog list
                if (_tileListCatalog.GetTile(entry.InterfaceUri) is {} catalogTile)
                    catalogTile.Status = AppTileStatus.Candidate;
            });
        _tileListMyApps.AddQueuedTiles();
        _appList = newAppList;

        foreach (var tile in newTiles)
        {
            var feed = await Task.Run(() =>
            {
                try
                {
                    return _feedManager.GetFresh(tile.InterfaceUri);
                }
                #region Error handling
                catch (OperationCanceledException)
                {
                    return null;
                }
                catch (Exception ex) when (ex is UriFormatException or IOException or WebException or UnauthorizedAccessException or SignatureException or InvalidDataException)
                {
                    Log.Warn(string.Format(Resources.UnableToLoadFeedForApp, tile.InterfaceUri), ex);
                    return null;
                }
                #endregion
            });
            if (feed != null)
            {
                tile.SetFeed(feed);
                SetIcon(tile, feed);
            }
            else tile.SetIcon(ImageResources.AppIcon);
        }
    }

    private readonly AppTileList _tileListCatalog;
    private ICatalogManager _catalogManager;
    private Catalog _catalog = new();

    /// <summary>
    /// Loads a cached version of the catalog from the disk.
    /// </summary>
    public void LoadCachedCatalog()
    {
        if (_catalogManager.TryGetCached() is {} catalog)
            SetCatalog(catalog);
    }

    /// <summary>
    /// Updates the catalog from the web.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading a local catalog file.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a local catalog file was not permitted.</exception>
    /// <exception cref="WebException">A problem occurred while fetching a remote catalog file.</exception>
    /// <exception cref="InvalidDataException">A problem occurred while deserializing the XML data.</exception>
    /// <exception cref="SignatureException">The signature data of a remote catalog file could not be verified.</exception>
    /// <exception cref="UriFormatException">An invalid catalog source is specified in the configuration file.</exception>
    public async Task UpdateCatalogAsync()
    {
        LoadServices();
        var catalogManager = _catalogManager;
        SetCatalog(await Task.Run(catalogManager.GetOnline));
    }

    private void SetCatalog(Catalog newCatalog)
    {
        var newTiles = new List<(AppTile tile, Feed feed)>();

        Merge.TwoWay(
            theirs: newCatalog.Feeds,
            mine: _catalog.Feeds,
            added: feed =>
            {
                if (feed.Uri == null) return;
                try
                {
                    var appEntry = _appList.GetEntry(feed.Uri);

                    var status = (appEntry == null)
                        ? AppTileStatus.Candidate
                        : appEntry.AccessPoints == null ? AppTileStatus.Added : AppTileStatus.Integrated;
                    var tile = _tileListCatalog.QueueNewTile(feed.Uri, feed.Name, status);
                    tile.SetFeed(feed);
                    newTiles.Add((tile, feed));
                }
                #region Error handling
                catch (InvalidOperationException)
                {
                    Log.Warn(string.Format(Resources.IgnoringDuplicateAppListEntry, feed.Uri));
                }
                #endregion
            },
            removed: feed =>
            {
                if (feed.Uri != null) _tileListCatalog.RemoveTile(feed.Uri);
            });
        _tileListCatalog.AddQueuedTiles();
        _catalog = newCatalog;

        foreach (var (tile, feed) in newTiles)
            SetIcon(tile, feed);
    }

    private IIconStore _iconStore;
    private readonly JobQueue _iconUpdateQueue;
    private readonly SemaphoreSlim _iconDownloadSemaphore = new(initialCount: 5);

    private async void SetIcon(AppTile tile, IIconContainer iconContainer)
    {
        var icon = iconContainer.Icons.GetIcon(Icon.MimeTypePng)
                ?? iconContainer.Icons.GetIcon(Icon.MimeTypeIco);

        if (icon == null)
        {
            tile.SetIcon(ImageResources.AppIcon);
            return;
        }

        await _iconDownloadSemaphore.WaitAsync();
        try
        {
            bool shouldRefresh = false;
            var data = await Task.Run(() => File.ReadAllBytes(_iconStore.Get(icon, out shouldRefresh)));
            tile.SetIcon(LoadImage(data));

            if (shouldRefresh) EnqueueIconUpdate(tile, icon);
        }
        #region Error handling
        catch (OperationCanceledException)
        {}
        catch (Exception ex) when (ex is WebException or InvalidDataException)
        {
            Log.Info(ex.Message, ex);
            tile.SetIcon(ImageResources.AppIcon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn(ex.Message, ex);
            tile.SetIcon(ImageResources.AppIcon);
        }
        #endregion
        finally
        {
            _iconDownloadSemaphore.Release();
        }
    }

    /// <summary>
    /// Loads an image from PNG or ICO data.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid image.</exception>
    private static Image LoadImage(byte[] data)
    {
        try
        {
            return new Bitmap(data);
        }
        #region Error handling
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException or Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            // Wrap exception since only certain exception types are allowed
            throw new InvalidDataException(ex.Message, ex);
        }
        #endregion
    }

    private void EnqueueIconUpdate(AppTile tile, Icon icon)
    {
        _iconUpdateQueue.Enqueue(() =>
        {
            try
            {
                var data = File.ReadAllBytes(_iconStore.GetFresh(icon));
                Application.Instance.AsyncInvoke(() =>
                {
                    try
                    {
                        tile.SetIcon(LoadImage(data));
                    }
                    #region Error handling
                    catch (InvalidDataException ex)
                    {
                        Log.Info(ex.Message, ex);
                    }
                    #endregion
                });
            }
            #region Error handling
            catch (OperationCanceledException)
            {}
            catch (Exception ex) when (ex is WebException or InvalidDataException)
            {
                Log.Info(ex.Message, ex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn(ex.Message, ex);
            }
            #endregion
        });
    }
}
