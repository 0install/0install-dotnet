// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains control logic for applying <see cref="Model.Capabilities.UrlProtocol"/> and <see cref="AccessPoints.UrlProtocol"/> on macOS systems.
/// </summary>
public static class UrlProtocol
{
    #region Register
    /// <summary>
    /// Registers a URL protocol in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="urlProtocol">The URL protocol to register.</param>
    /// <param name="machineWide">Register the URL protocol machine-wide instead of just for the current user.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="accessPoint">Indicates that the handler shall become the default handler for the protocol.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Register(AppEntry appEntry, FeedTarget target, Model.Capabilities.UrlProtocol urlProtocol, IIconStore iconStore, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (urlProtocol == null) throw new ArgumentNullException(nameof(urlProtocol));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        if (urlProtocol.GetOpenVerb() is not {} verb) return;

        var schemes = GetSchemes(urlProtocol);
        if (schemes.Count == 0) return;

        var handler = new AppBundle.Handler(
            AppBundle.GetLaunch(target, verb),
            urlProtocol.Descriptions.GetBestLanguage(CultureInfo.CurrentUICulture),
            ContentTypes: [],
            Extensions: [],
            schemes,
            ExportedTypes: []);
        AppBundle.Add(appEntry, target, new(GetID(urlProtocol), accessPoint, Handler: handler), iconStore, machineWide);
    }

    /// <summary>
    /// Returns the URL schemes handled by a URL protocol.
    /// </summary>
    internal static IReadOnlyList<string> GetSchemes(Model.Capabilities.UrlProtocol urlProtocol)
    {
        var schemes = urlProtocol.KnownPrefixes is []
            ? [urlProtocol.ID]
            : urlProtocol.KnownPrefixes.Select(x => x.Value);
        return schemes.Select(x => x.ToLowerInvariant())
                      .Where(Uri.CheckSchemeName)
                      .Distinct()
                      .ToList();
    }
    #endregion

    #region Unregister
    /// <summary>
    /// Unregisters a URL protocol in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="urlProtocol">The URL protocol to remove.</param>
    /// <param name="machineWide">Unregister the URL protocol machine-wide instead of just for the current user.</param>
    /// <param name="accessPoint">Indicates that the handler was the default handler for the protocol.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Unregister(AppEntry appEntry, Model.Capabilities.UrlProtocol urlProtocol, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (urlProtocol == null) throw new ArgumentNullException(nameof(urlProtocol));
        #endregion

        AppBundle.Remove(appEntry, GetID(urlProtocol), accessPoint, machineWide);
    }
    #endregion

    private static string GetID(Model.Capabilities.UrlProtocol urlProtocol) => $"url-protocol/{urlProtocol.ID}";
}
