// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Runtime.Versioning;
using Microsoft.Win32;
using NanoByte.Common.Native;

namespace ZeroInstall.DesktopIntegration.Windows;

/// <summary>
/// Manages the PATH environment variable.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PathEnv
{
    /// <summary>
    /// Adds a directory to the search PATH.
    /// </summary>
    /// <param name="directory">The directory to add to the search PATH.</param>
    /// <param name="machineWide"><c>true</c> to use the machine-wide PATH variable; <c>false</c> for the per-user variant.</param>
    public static void AddDir(string directory, bool machineWide)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(directory)) throw new ArgumentNullException(nameof(directory));
        #endregion

        string[] directories = Get(machineWide);
        if (!directories.Any(x => IsSameDir(x, directory)))
            Set([..directories, directory], machineWide);
    }

    /// <summary>
    /// Removes a directory from the search PATH.
    /// </summary>
    /// <param name="directory">The directory to remove from the search PATH.</param>
    /// <param name="machineWide"><c>true</c> to use the machine-wide PATH variable; <c>false</c> for the per-user variant.</param>
    public static void RemoveDir(string directory, bool machineWide)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(directory)) throw new ArgumentNullException(nameof(directory));
        #endregion

        string[] directories = Get(machineWide);
        if (directories.Any(x => IsSameDir(x, directory)))
            Set(directories.Where(x => !IsSameDir(x, directory)), machineWide);
    }

    /// <summary>
    /// Returns the current search PATH.
    /// </summary>
    /// <param name="machineWide"><c>true</c> to use the machine-wide PATH variable; <c>false</c> for the per-user variant.</param>
    /// <returns>The individual directories listed in the search path. References to other environment variables (e.g., <c>%USERPROFILE%</c>) are not expanded.</returns>
    public static string[] Get(bool machineWide)
    {
        using var key = OpenKey(machineWide);
        string? value = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        return (value ?? "").Split([Path.PathSeparator], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Sets the current search PATH.
    /// </summary>
    /// <param name="directories">The individual directories to list in the search PATH. May contain references to other environment variables (e.g., <c>%USERPROFILE%</c>).</param>
    /// <param name="machineWide"><c>true</c> to use the machine-wide PATH variable; <c>false</c> for the per-user variant.</param>
    public static void Set(IEnumerable<string> directories, bool machineWide)
    {
        #region Sanity checks
        if (directories == null) throw new ArgumentNullException(nameof(directories));
        #endregion

        string value = string.Join(Path.PathSeparator.ToString(), directories);
        using var key = OpenKey(machineWide, writable: true);
        if (value.Length == 0) key.DeleteValue(ValueName, throwOnMissingValue: false);
        else key.SetValue(ValueName, value, RegistryValueKind.ExpandString);
        WindowsUtils.NotifyEnvironmentChanged();
    }

    private const string ValueName = "Path";

    private static RegistryKey OpenKey(bool machineWide, bool writable = false)
        => machineWide
            ? Registry.LocalMachine.OpenSubKeyChecked(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", writable)
            : Registry.CurrentUser.OpenSubKeyChecked("Environment", writable);

    private static bool IsSameDir(string entry, string directory)
        => Paths.AreEqual(Environment.ExpandEnvironmentVariables(entry), directory);
}
