// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Net.Http.Headers;
using ICSharpCode.SharpZipLib.Zip;
using NanoByte.Common.Dispatch;
using NanoByte.Common.Net;
using NanoByte.Common.Streams;
using ZeroInstall.DesktopIntegration.AccessPoints;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.DesktopIntegration;

/// <summary>
/// Synchronizes the <see cref="AppList"/> with other computers.
/// </summary>
/// <remarks>
/// To prevent race-conditions there may only be one desktop integration class instance active at any given time.
/// This class acquires a mutex upon calling its constructor and releases it upon calling <see cref="IDisposable.Dispose"/>.
/// </remarks>
[MustDisposeResource]
public class SyncIntegrationManager : IntegrationManager
{
    /// <summary>
    /// The suffix added to the <see cref="AppList"/> path to store a copy of the state at the last sync point.
    /// </summary>
    public const string AppListLastSyncSuffix = ".last-sync";

    /// <summary>
    /// Returns the name of the file on the sync server that stores the <see cref="AppList"/>.
    /// </summary>
    /// <param name="machineWide"><c>true</c> for the machine-wide <see cref="AppList"/>; <c>false</c> for the current user's <see cref="AppList"/>.</param>
    public static string GetAppListFileName(bool machineWide)
        => machineWide ? "app-list-machine" : "app-list";

    private readonly Uri _syncServer;
    private readonly Converter<FeedUri, Feed> _feedRetriever;
    private readonly AppList _appListLastSync;
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Creates a new sync manager. Performs Mutex-based locking!
    /// </summary>
    /// <param name="config">Configuration for communicating with a sync server.</param>
    /// <param name="feedRetriever">Callback method used to retrieve additional <see cref="Feed"/>s on demand.</param>
    /// <param name="handler">A callback object used when the user is to be informed about the progress of long-running operations such as downloads.</param>
    /// <param name="machineWide">Apply operations machine-wide instead of just for the current user.</param>
    /// <exception cref="IOException">A problem occurred while accessing the <see cref="AppList"/> file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read or write access to the <see cref="AppList"/> file is not permitted or another desktop integration class is currently active.</exception>
    /// <exception cref="InvalidDataException">A problem occurred while deserializing an XML file.</exception>
    public SyncIntegrationManager(Config config, Converter<FeedUri, Feed> feedRetriever, ITaskHandler handler, bool machineWide = false)
        : base(config, handler, machineWide)
    {
        if (!config.IsSyncConfigured) throw new InvalidDataException(Resources.PleaseConfigSync);
        _syncServer = config.SyncServer.EnsureTrailingSlash();

        _feedRetriever = feedRetriever ?? throw new ArgumentNullException(nameof(feedRetriever));

        if (File.Exists(AppListPath + AppListLastSyncSuffix)) _appListLastSync = XmlStorage.LoadXml<AppList>(AppListPath + AppListLastSyncSuffix);
        else
        {
            _appListLastSync = new AppList();
            _appListLastSync.SaveXml(AppListPath + AppListLastSyncSuffix);
        }

        _httpClient = new(new HttpClientHandler
        {
            Credentials = Config.SyncServerKerberos
                ? Config.SyncServerCredentials ?? CredentialCache.DefaultCredentials
                : null
        })
        {
            DefaultRequestHeaders =
            {
                Authorization = Config.SyncServerKerberos ? null : Config.SyncServerCredentials?.ToBasicAuth(),
                CacheControl = new() {NoCache = true}
            }
        };
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        try
        {
            _httpClient.Dispose();
        }
        finally
        {
            base.Dispose();
        }
    }

    /// <summary>
    /// Synchronize the <see cref="AppList"/> with the sync server and (un)apply <see cref="AccessPoint"/>s accordingly.
    /// </summary>
    /// <param name="resetMode">Controls how synchronization data is reset.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="InvalidDataException">A problem occurred while deserializing an XML file or the specified crypto key was wrong.</exception>
    /// <exception cref="KeyNotFoundException">An <see cref="AccessPoint"/> reference to a <see cref="Capability"/> is invalid.</exception>
    /// <exception cref="ConflictException">One or more new <see cref="AccessPoint"/> would cause a conflict with the existing <see cref="AccessPoint"/>s in <see cref="AppList"/>.</exception>
    /// <exception cref="WebException">A problem occurred while communicating with the sync server or while downloading additional data (such as icons).</exception>
    /// <exception cref="IOException">A problem occurs while writing to the filesystem or registry.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem or registry is not permitted.</exception>
    public void Sync(SyncResetMode resetMode = SyncResetMode.None)
    {
        var uri = new Uri(_syncServer, new Uri(GetAppListFileName(MachineWide), UriKind.Relative));

        ExceptionUtils.Retry<SyncRaceException>(() =>
        {
            Handler.CancellationToken.ThrowIfCancellationRequested();

            var (data, etag) = resetMode switch
            {
                SyncResetMode.Server => default,
                _ => DownloadAppList(uri)
            };

            HandleDownloadedAppList(data ?? [], resetClient: resetMode == SyncResetMode.Client);

            if (resetMode != SyncResetMode.Client)
                UploadAppList(uri, etag, overwrite: resetMode == SyncResetMode.Server);
        }, maxRetries: 3);

        // Save reference point for future syncs
        AppList.SaveXml(AppListPath + AppListLastSyncSuffix);

        Handler.CancellationToken.ThrowIfCancellationRequested();
    }

    private (byte[]? data, string? etag) DownloadAppList(Uri uri)
    {
        if (uri.IsFile)
        {
            try
            {
                return (File.ReadAllBytes(uri.LocalPath), null);
            }
            catch (FileNotFoundException)
            {
                return default;
            }
        }

        return Handler.RunTaskAndReturn(ResultTask.Create(Resources.SyncDownloading, () =>
        {
            try
            {
                using var response = _httpClient.Send(new(HttpMethod.Get, uri), Handler.CancellationToken);
                if (response.StatusCode == HttpStatusCode.Unauthorized) throw new WebException(Resources.SyncCredentialsInvalid);
                response.EnsureSuccessStatusCode();

                using var stream = response.Content.ReadAsStream(Handler.CancellationToken);
                return (stream.ReadAll().AsArray(), response.Headers.ETag?.Tag);
            }
            #region Error handling
            catch (HttpRequestException ex)
            {
                // Wrap exception since only certain exception types are allowed
                throw ex.AsWebException();
            }
            #endregion
        }));
    }

    /// <summary>
    /// Upload the encrypted AppList back to the server (unless the client was reset)
    /// </summary>
    /// <param name="uri">The URI to upload to.</param>
    /// <param name="lastEtag">The ETag of the data previously downloaded from the server; <c>null</c> if there was none.</param>
    /// <param name="overwrite">Set to <c>true</c> to replace any existing data on the server, even if it was created by another client in the meantime.</param>
    private void UploadAppList(Uri uri, string? lastEtag, bool overwrite)
    {
        var memoryStream = new MemoryStream();
        AppList.SaveXmlZip(memoryStream, Config.SyncCryptoKey);

        if (uri.IsFile)
        {
            memoryStream.CopyToFile(uri.LocalPath);
            return;
        }

        Handler.RunTask(new ActionTask(Resources.SyncUploading, () =>
        {
            try
            {
                memoryStream.Position = 0;
                var request = new HttpRequestMessage(HttpMethod.Put, uri) {Content = new StreamContent(memoryStream)};
                if (!string.IsNullOrEmpty(lastEtag)) request.Headers.IfMatch.Add(new(lastEtag));
                else if (!overwrite) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any); // Detect data created by another client in the meantime

                using var response = _httpClient.Send(request, Handler.CancellationToken);
                if (response.StatusCode == HttpStatusCode.PreconditionFailed) throw new SyncRaceException();
                response.EnsureSuccessStatusCode();
            }
            #region Error handling
            catch (HttpRequestException ex)
            {
                // Wrap exception since only certain exception types are allowed
                throw ex.AsWebException();
            }
            #endregion
        }));
    }

    private void HandleDownloadedAppList(byte[] appListData, bool resetClient)
    {
        if (appListData.Length == 0) return;

        AppList serverList;
        try
        {
            serverList = AppList.LoadXmlZip(new MemoryStream(appListData), Config.SyncCryptoKey);
        }
        #region Error handling
        catch (ZipException ex)
        {
            // Wrap exception to add context information
            if (ex.Message == "Invalid password") throw new InvalidDataException(Resources.SyncCryptoKeyInvalid);
            throw new InvalidDataException(Resources.SyncServerDataDamaged, ex);
        }
        #endregion

        Handler.CancellationToken.ThrowIfCancellationRequested();
        try
        {
            MergeData(serverList, resetClient);
        }
        #region Error handling
        catch (KeyNotFoundException ex)
        {
            // Wrap exception since only certain exception types are allowed
            throw new InvalidDataException(ex.Message, ex);
        }
        #endregion
        finally
        {
            Finish();
        }

        Handler.CancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Merges a new <see cref="IntegrationManagerBase.AppList"/> with the existing data. Performs a three-way merge using <see cref="_appListLastSync"/> as the base.
    /// </summary>
    /// <param name="remoteAppList">The remote <see cref="AppList"/> to merge in.</param>
    /// <param name="resetClient">Set to <c>true</c> to completely replace the contents of <see cref="IIntegrationManager.AppList"/> with <paramref name="remoteAppList"/> instead of merging the two.</param>
    private void MergeData(AppList remoteAppList, bool resetClient)
    {
        var toAdd = new List<AppEntry>();
        var toRemove = new List<AppEntry>();

        if (resetClient)
        {
            Merge.TwoWay(
                theirs: remoteAppList.Entries,
                mine: AppList.Entries,
                added: toAdd, removed: toRemove);
        }
        else
        {
            Merge.ThreeWay(
                reference: _appListLastSync.Entries,
                theirs: remoteAppList.Entries,
                mine: AppList.Entries,
                added: toAdd, removed: toRemove);
        }

        CheckForConflicts(toAdd, toRemove);

        void AddAppHelper(AppEntry prototype) => AddAppInternal(prototype, _feedRetriever);

        void UndoRemoveAppHelper(AppEntry appEntry)
        {
            // An app that could not be removed is still listed, but some of its access points may already be gone
            if (AppList.Entries.Contains(appEntry)) RepairAppInternal(appEntry, _feedRetriever(appEntry.EffectiveRequirements.InterfaceUri));
            else AddAppHelper(appEntry);
        }

        void UndoAddAppHelper(AppEntry prototype)
        {
            // An app that could not be added is not listed and its access points may belong to other apps
            if (AppList.Entries.Contains(prototype)) RemoveAppInternal(prototype);
        }

        Handler.RunTask(ForEachTask.Create(Resources.ApplyingChanges, toRemove, RemoveAppInternal, UndoRemoveAppHelper));
        Handler.RunTask(ForEachTask.Create(Resources.ApplyingChanges, toAdd, AddAppHelper, UndoAddAppHelper));
    }

    /// <summary>
    /// Checks whether changes to the <see cref="AppList"/> would cause conflicts, without actually performing them yet.
    /// </summary>
    /// <param name="toAdd">The entries that will be added to the <see cref="AppList"/>.</param>
    /// <param name="toRemove">The entries that will be removed from the <see cref="AppList"/> first.</param>
    /// <exception cref="KeyNotFoundException">An <see cref="AccessPoint"/> reference to a <see cref="Capability"/> is invalid.</exception>
    /// <exception cref="ConflictException">One or more of the <see cref="AccessPoint"/>s in <paramref name="toAdd"/> would cause a conflict.</exception>
    private void CheckForConflicts(IEnumerable<AppEntry> toAdd, ICollection<AppEntry> toRemove)
    {
        var newAppList = new AppList {Entries = {AppList.Entries.Where(x => !toRemove.Contains(x))}};
        foreach (var appEntry in toAdd)
        {
            if (appEntry.AccessPoints != null && appEntry.IsForCurrentMachine())
                newAppList.CheckForConflicts(appEntry.AccessPoints.Entries, appEntry);
            newAppList.Entries.Add(appEntry);
        }
    }
}
