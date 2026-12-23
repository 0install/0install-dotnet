// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Runtime.Versioning;
using NanoByte.Common.Info;
using NanoByte.Common.Native;
using ZeroInstall.DesktopIntegration.Windows;
using Unix = ZeroInstall.DesktopIntegration.Unix;

namespace ZeroInstall.Commands.Desktop;

partial class SelfManager
{
    private const string UninstallID = "Zero Install_is1";
    private const string MenuEntryID = "zeroinstall";

    /// <summary>
    /// Adds Zero Install to the start menu and the PATH environment variable.
    /// </summary>
    /// <param name="size">The size of the installed files in bytes.</param>
    /// <param name="libraryMode">Deploy Zero Install as a library for use by other applications. Do not create menu or uninstall entries.</param>
    private void DesktopIntegrationApply(long size, bool libraryMode)
    {
        if (WindowsUtils.IsWindows) DesktopIntegrationApplyWindows(size, libraryMode);
        else if (UnixUtils.IsUnix) DesktopIntegrationApplyUnix(libraryMode);
    }

    [SupportedOSPlatform("windows")]
    private void DesktopIntegrationApplyWindows(long size, bool libraryMode)
    {
        Handler.RunTask(new ActionTask(Resources.DesktopIntegrationApply, () =>
        {
            if (!libraryMode)
            {
                UninstallEntry.Register(
                    id: UninstallID,
                    name: "Zero Install",
                    uninstallCommand: [Paths.Combine(TargetDir, "0install-win.exe"), Self.Name, Self.Remove.Name],
                    publisher: "0install.net",
                    homepage: new("https://0install.net/"),
                    iconPath: Paths.Combine(TargetDir, "ZeroInstall.exe"),
                    version: AppInfo.Current.Version,
                    size: size,
                    machineWide: MachineWide);

                Shortcut.Create(
                    path: Shortcut.GetStartMenuPath("", "Zero Install", MachineWide),
                    targetPath: Paths.Combine(TargetDir, "ZeroInstall.exe"),
                    appId: "ZeroInstall");

                // Removed support for OneGet
                RegistryUtils.DeleteSoftwareValue(@"Microsoft\PackageManagement", "ZeroInstall", MachineWide);
            }

            PathEnv.AddDir(TargetDir, MachineWide);
        }));
    }

    private void DesktopIntegrationApplyUnix(bool libraryMode)
    {
        Handler.RunTask(new ActionTask(Resources.DesktopIntegrationApply, () =>
        {
            if (ZeroInstallDeployment.FindExecutable(TargetDir) is {} exec)
                CreateAlias(exec, "0install");
            if (ZeroInstallDeployment.FindExecutable(TargetDir, gui: true) is {} guiExec)
                CreateAlias(guiExec, "0install-gui");

            if (!libraryMode && !UnixUtils.IsMacOSX)
                CreateCentralMenuEntry();
        }));

        void CreateCentralMenuEntry()
        {
            string executablePath = Paths.Combine(ZeroInstallDeployment.GetBinaryDir(TargetDir), "ZeroInstall");
            if (!File.Exists(executablePath)) return;

            string iconPath = Paths.Combine(ZeroInstallDeployment.GetBinaryDir(TargetDir), "ZeroInstall.png");
            try
            {
                Unix.FreeDesktop.CreateMenuEntry(
                    id: MenuEntryID,
                    name: "Zero Install",
                    executablePath: executablePath,
                    categories: ["System", "PackageManager"],
                    machineWide: MachineWide,
                    iconPath: File.Exists(iconPath) ? iconPath : null,
                    comment: Resources.DescriptionCentral,
                    startupWMClass: MenuEntryID);
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Unable to create menu entry for {executablePath}", ex);
            }
            #endregion
        }

        void CreateAlias(string executablePath, string aliasName)
        {
            try
            {
                Unix.AppAlias.Create(executablePath, aliasName, MachineWide);
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Unable to create '{aliasName}' alias for {executablePath}", ex);
            }
            #endregion
        }
    }

    /// <summary>
    /// Removes Zero Install from the start menu and the PATH environment variable.
    /// </summary>
    private void DesktopIntegrationRemove()
    {
        if (WindowsUtils.IsWindows) DesktopIntegrationRemoveWindows();
        else if (UnixUtils.IsUnix) DesktopIntegrationRemoveUnix();
    }

    [SupportedOSPlatform("windows")]
    private void DesktopIntegrationRemoveWindows()
    {
        Handler.RunTask(new ActionTask(Resources.DesktopIntegrationRemove, () =>
        {
            PathEnv.RemoveDir(TargetDir, MachineWide);

            string path = Shortcut.GetStartMenuPath("", "Zero Install", MachineWide);
            if (File.Exists(path)) File.Delete(path);

            UninstallEntry.Unregister(UninstallID, MachineWide);
        }));
    }

    private void DesktopIntegrationRemoveUnix()
    {
        Handler.RunTask(new ActionTask(Resources.DesktopIntegrationRemove, () =>
        {
            RemoveAlias("0install");
            RemoveAlias("0install-gui");

            try
            {
                RemoveLibraryLinkToTarget();
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Unable to remove link to Zero Install", ex);
            }
            #endregion

            if (!UnixUtils.IsMacOSX)
            {
                try
                {
                    Unix.FreeDesktop.RemoveMenuEntry(MenuEntryID, MachineWide);
                }
                #region Error handling
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("Unable to remove menu entry for Zero Install", ex);
                }
                #endregion
            }
        }));

        void RemoveAlias(string aliasName)
        {
            try
            {
                Unix.AppAlias.Remove(aliasName, MachineWide);
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Unable to remove '{aliasName}' alias", ex);
            }
            #endregion
        }
    }
}
