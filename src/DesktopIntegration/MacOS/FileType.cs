// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains control logic for applying <see cref="Model.Capabilities.FileType"/> and <see cref="AccessPoints.FileType"/> on macOS systems.
/// </summary>
public static class FileType
{
    #region Register
    /// <summary>
    /// Registers a file type in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="fileType">The file type to register.</param>
    /// <param name="machineWide">Register the file type machine-wide instead of just for the current user.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="accessPoint">Indicates that the file associations shall become default handlers for their respective types.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Register(AppEntry appEntry, FeedTarget target, Model.Capabilities.FileType fileType, IIconStore iconStore, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (fileType == null) throw new ArgumentNullException(nameof(fileType));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        if (fileType.GetOpenVerb() is not {} verb) return;

        var handler = GetHandler(fileType, AppBundle.GetLaunch(target, verb), includeMimeTypes: !accessPoint);
        if (handler.ContentTypes.Count == 0) return;

        AppBundle.Add(appEntry, target, new(GetID(fileType), accessPoint, Handler: handler), iconStore, machineWide);
    }

    /// <summary>
    /// Determines the Uniform Type Identifiers for a file type, declaring new ones for extensions the system does not know.
    /// </summary>
    /// <param name="fileType">The file type.</param>
    /// <param name="launch">The command-line for opening files.</param>
    /// <param name="includeMimeTypes">Also handle the types the MIME types specified in the feed map to. These may be more generic than the file extensions.</param>
    internal static AppBundle.Handler GetHandler(Model.Capabilities.FileType fileType, AppBundle.Launch launch, bool includeMimeTypes)
    {
        string? description = fileType.Descriptions.GetBestLanguage(CultureInfo.CurrentUICulture);
        var extensions = fileType.Extensions.Where(x => !string.IsNullOrEmpty(x.Value)).ToList();

        var contentTypes = new List<string>();
        var unknown = new List<FileTypeExtension>();
        foreach (var extension in extensions)
        {
            if (LaunchServices.GetTypeForExtension(extension.Value) is {} uti) contentTypes.Add(uti);
            else unknown.Add(extension);

            if (includeMimeTypes && !string.IsNullOrEmpty(extension.MimeType) && LaunchServices.GetTypeForMimeType(extension.MimeType) is {} mimeUti)
                contentTypes.Add(mimeUti);
        }

        var exportedTypes = new List<AppBundle.ExportedType>();
        if (unknown.Count != 0)
        {
            var exported = new AppBundle.ExportedType(
                GetExportedTypeID(fileType.ID),
                description,
                unknown.Select(x => x.Value.TrimStart('.')).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                unknown.Select(x => x.MimeType).WhereNotNull().Where(x => x.Length != 0).Distinct().ToList());
            exportedTypes.Add(exported);
            contentTypes.Add(exported.Identifier);
        }

        return new(
            launch,
            description,
            contentTypes.Distinct().ToList(),
            extensions.Select(x => x.Value.TrimStart('.')).Where(x => x.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Schemes: [],
            exportedTypes);
    }

    /// <summary>
    /// Returns the Uniform Type Identifier to declare for a file type with extensions the system does not know.
    /// </summary>
    internal static string GetExportedTypeID(string fileTypeID)
        => "net.0install.filetype." + new string(fileTypeID.Select(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-' ? c : '-').ToArray());
    #endregion

    #region Unregister
    /// <summary>
    /// Unregisters a file type in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="fileType">The file type to remove.</param>
    /// <param name="machineWide">Unregister the file type machine-wide instead of just for the current user.</param>
    /// <param name="accessPoint">Indicates that the file associations were default handlers for their respective types.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Unregister(AppEntry appEntry, Model.Capabilities.FileType fileType, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (fileType == null) throw new ArgumentNullException(nameof(fileType));
        #endregion

        AppBundle.Remove(appEntry, GetID(fileType), accessPoint, machineWide);
    }
    #endregion

    private static string GetID(Model.Capabilities.FileType fileType) => $"file-type/{fileType.ID}";
}
