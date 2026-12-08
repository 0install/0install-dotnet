// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Contains control logic for applying <see cref="Model.Capabilities.DefaultProgram"/> and <see cref="AccessPoints.DefaultProgram"/> on macOS systems.
/// </summary>
public static class DefaultProgram
{
    #region Register
    /// <summary>
    /// Registers an application as a candidate for a default program for some service in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="target">The application being integrated.</param>
    /// <param name="defaultProgram">The default program information to be registered.</param>
    /// <param name="machineWide">Apply the registration machine-wide instead of just for the current user.</param>
    /// <param name="iconStore">Stores icon files downloaded from the web as local files.</param>
    /// <param name="accessPoint">Indicates that the program should be set as the current default for the service it provides.</param>
    /// <exception cref="OperationCanceledException">The user canceled the task.</exception>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="WebException">A problem occurred while downloading additional data (such as icons).</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Register(AppEntry appEntry, FeedTarget target, Model.Capabilities.DefaultProgram defaultProgram, IIconStore iconStore, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (defaultProgram == null) throw new ArgumentNullException(nameof(defaultProgram));
        if (iconStore == null) throw new ArgumentNullException(nameof(iconStore));
        #endregion

        var (schemes, contentTypes, extensions) = GetTypes(defaultProgram.Service);
        if (schemes.Count == 0 && contentTypes.Count == 0) return;

        var verb = defaultProgram.GetOpenVerb() ?? new Verb {Name = Verb.NameOpen};
        var handler = new AppBundle.Handler(
            AppBundle.GetLaunch(target, verb),
            defaultProgram.Descriptions.GetBestLanguage(CultureInfo.CurrentUICulture),
            contentTypes,
            extensions,
            schemes,
            ExportedTypes: []);
        AppBundle.Add(appEntry, target, new(GetID(defaultProgram), accessPoint, Handler: handler), iconStore, machineWide);
    }

    /// <summary>
    /// Returns the URL schemes, Uniform Type Identifiers and file extensions that correspond to a service. Empty if there is no clear equivalent on macOS.
    /// </summary>
    internal static (IReadOnlyList<string> schemes, IReadOnlyList<string> contentTypes, IReadOnlyList<string> extensions) GetTypes(string service)
        => service switch
        {
            Model.Capabilities.DefaultProgram.ServiceInternet => (["http", "https"], ["public.html"], ["html", "htm"]),
            Model.Capabilities.DefaultProgram.ServiceMail => (["mailto"], [], []),
            Model.Capabilities.DefaultProgram.ServiceCalender => ([], ["com.apple.ical.ics"], ["ics"]),
            Model.Capabilities.DefaultProgram.ServiceContacts => ([], ["public.vcard"], ["vcf", "vcard"]),
            Model.Capabilities.DefaultProgram.ServiceInternetCall => (["tel"], [], []),
            _ => ([], [], [])
        };
    #endregion

    #region Unregister
    /// <summary>
    /// Unregisters an application as a candidate for a default program in the current system.
    /// </summary>
    /// <param name="appEntry">The application being integrated.</param>
    /// <param name="defaultProgram">The default program information to be removed.</param>
    /// <param name="machineWide">Apply the registration machine-wide instead of just for the current user.</param>
    /// <param name="accessPoint">Indicates that the program was set as the current default for the service it provides.</param>
    /// <exception cref="IOException">A problem occurred while writing to the filesystem.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the filesystem is not permitted.</exception>
    public static void Unregister(AppEntry appEntry, Model.Capabilities.DefaultProgram defaultProgram, bool machineWide, bool accessPoint = false)
    {
        #region Sanity checks
        if (appEntry == null) throw new ArgumentNullException(nameof(appEntry));
        if (defaultProgram == null) throw new ArgumentNullException(nameof(defaultProgram));
        #endregion

        AppBundle.Remove(appEntry, GetID(defaultProgram), accessPoint, machineWide);
    }
    #endregion

    private static string GetID(Model.Capabilities.DefaultProgram defaultProgram) => $"default-program/{defaultProgram.Service}/{defaultProgram.ID}";
}
