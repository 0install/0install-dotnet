// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using NanoByte.Common.Native;

namespace ZeroInstall.Commands.Desktop;

partial class Self
{
    /// <summary>
    /// Deploys Zero Install to a target directory and integrates it in the system.
    /// </summary>
    public class Deploy : SelfSubCommand
    {
        public const string Name = "deploy";
        public override string Description => Resources.DescriptionMaintenanceDeploy;
        public override string Usage => "[TARGET]";
        protected override int AdditionalArgsMax => 1;

        /// <summary>Apply operations machine-wide instead of just for the current user.</summary>
        private bool _machineWide;

        /// <summary>Create a portable installation.</summary>
        private bool _portable;

        /// <summary>Deploy Zero Install as a library for use by other applications without its own desktop integration.</summary>
        private bool _library;

        /// <summary>Indicates whether the installer shall restart the <see cref="Central"/> GUI after the installation.</summary>
        private bool _restartCentral;

        public Deploy(ICommandHandler handler)
            : base(handler)
        {
            Options.Add("m|machine", () => Resources.OptionMachine, _ => _machineWide = true);
            Options.Add("p|portable", () => Resources.OptionPortable, _ => _portable = true);
            Options.Add("l|library", () => Resources.OptionLibrary, _ => _library = true);
            Options.Add("restart-central", () => Resources.OptionRestartCentral, _ => _restartCentral = true);
        }

        public override ExitCode Execute()
        {
            string targetDir = GetTargetDir();
            string? libraryDir = _portable || _library ? null : GetSeparateLibraryDir(_machineWide);
            if (_machineWide && !OSUtils.IsAdmin)
                throw new NotAdminException(Resources.MustBeAdminForMachineWide);
            if (!_portable && !_library)
            {
                if (ZeroInstallInstance.FindOtherDeployment(_machineWide) is {} existing && existing != targetDir
                 && !(libraryDir != null && Paths.AreEqual(existing, libraryDir))) // Will be moved rather than kept in parallel
                {
                    string hint = string.Format(Resources.ExistingInstance, existing);
                    if (!Handler.Ask(string.Format(Resources.AskDeployNewTarget, targetDir) + Environment.NewLine + hint, defaultAnswer: true, alternateMessage: hint))
                        return ExitCode.UserCanceled;
                }
                else if (!Handler.Ask(Resources.AskDeployZeroInstall, defaultAnswer: true))
                    return ExitCode.UserCanceled;
            }

            bool newDirectory = !Directory.Exists(targetDir);
            PerformDeploy(targetDir);
            if (libraryDir != null && !Paths.AreEqual(libraryDir, targetDir))
                ReplaceLibrary(libraryDir, targetDir);

            if (_restartCentral)
                RestartCentral(targetDir);
            else if (_portable)
                Handler.OutputLow(Resources.PortableMode, string.Format(Resources.DeployedPortable, targetDir));
            else if (newDirectory && !_library && !Handler.IsGui)
                Handler.OutputLow(Resources.Added0installToPath, Resources.ReopenTerminal);

            return ExitCode.OK;
        }

        private string GetTargetDir()
        {
            if (AdditionalArgs is [])
            {
                if (_portable) throw new OptionException(string.Format(Resources.DeployMissingTargetForPortable, "--portable"), "portable");
                if (!_machineWide && IsUnregisteredInMachineWideDefault)
                {
                    Log.Info($"Detected that '{ZeroInstallInstance.DeploymentRoot}' is an unregistered instance of Zero Install in the default machine-wide location.");
                    _machineWide = true;
                }
                return GetDefaultTargetDir(_machineWide, _library);
            }
            else return GetCustomTargetDir();
        }

        /// <summary>
        /// Gets the directory the current Zero Install instance is deployed to if no explicit target is specified.
        /// </summary>
        /// <param name="machineWide"><c>true</c> for a machine-wide deployment; <c>false</c> for a user-specific deployment.</param>
        /// <param name="libraryMode"><c>true</c> to deploy as a library for use by other applications.</param>
        /// <returns>The directory of an existing registered deployment, unless it needs to be moved because it is no longer used in library mode; the default location otherwise.</returns>
        /// <exception cref="PlatformNotSupportedException">The current platform is not supported.</exception>
        public static string GetDefaultTargetDir(bool machineWide, bool libraryMode = false)
            => ZeroInstallDeployment.GetPath(machineWide) is {} existing
            && (libraryMode || !IsInSeparateLibraryDir(existing, machineWide))
                ? existing
                : ZeroInstallDeployment.GetDefaultPath(machineWide, appBundle: ZeroInstallInstance.IsAppBundle, libraryMode);

        /// <summary>
        /// Gets the default directory for library mode if it differs from the one for normal deployments.
        /// </summary>
        /// <returns>The directory; <c>null</c> if library mode uses the same directory as normal deployments.</returns>
        private static string? GetSeparateLibraryDir(bool machineWide)
            => ZeroInstallInstance.IsAppBundle
                ? ZeroInstallDeployment.GetDefaultPath(machineWide, appBundle: true, libraryMode: true)
                : null;

        /// <summary>
        /// Indicates whether an existing registered deployment was made in library mode and is located in the directory reserved for that.
        /// </summary>
        private static bool IsInSeparateLibraryDir(string existing, bool machineWide)
            => GetSeparateLibraryDir(machineWide) is {} libraryDir
            && Paths.AreEqual(existing, libraryDir)
            && ZeroInstallDeployment.IsLibraryMode(machineWide);

        /// <summary>
        /// Indicates whether the current Zero Install instance is located in the default machine-wide location without being registered.
        /// </summary>
        public static bool IsUnregisteredInMachineWideDefault
            => UnixUtils.IsUnix
            && !Locations.IsPortable
            && ZeroInstallDeployment.GetPath(machineWide: false) == null
            && ZeroInstallDeployment.GetPath(machineWide: true) == null
            && Paths.AreEqual(ZeroInstallInstance.DeploymentRoot, GetDefaultTargetDir(machineWide: true));

        private string GetCustomTargetDir()
        {
            string targetDir = Paths.Absolute(AdditionalArgs[0]);

            if (ZeroInstallDeployment.IsPortable(targetDir))
            {
                Log.Info($"Detected that '{targetDir}' is an existing portable instance of Zero Install.");
                _portable = true;
            }

            if (_portable)
            {
                if (_machineWide)
                    throw new OptionException(string.Format(Resources.ExclusiveOptions, "--portable", "--machine"), "machine");
            }
            else if (!_machineWide)
            {
                if (ZeroInstallDeployment.GetPath(machineWide: true) == targetDir)
                {
                    Log.Info($"Detected that '{targetDir}' is an existing machine-wide instance of Zero Install.");
                    _machineWide = true;
                }
                else if (Paths.AreEqual(ZeroInstallDeployment.GetPath(machineWide: false), targetDir))
                    Log.Info($"Detected that '{targetDir}' is an existing user-specific instance of Zero Install.");
                else if (!targetDir.StartsWithOrdinal(Locations.HomeDir))
                {
                    string hint = string.Format(Resources.DeployTargetOutsideHome, targetDir);
                    if (Handler.Ask(Resources.AskDeployMachineWide + Environment.NewLine + hint, defaultAnswer: false, alternateMessage: hint))
                        _machineWide = true;
                }
            }
            return targetDir;
        }

        private void PerformDeploy(string targetDir)
        {
            using var manager = new SelfManager(targetDir, Handler, _machineWide, _portable);
            Log.Info($"Deploying Zero Install from '{ZeroInstallInstance.DeploymentRoot}' to '{targetDir}'");
            manager.Deploy(_library);
        }

        /// <summary>
        /// Replaces a library mode deployment that was superseded by a normal deployment.
        /// </summary>
        private void ReplaceLibrary(string libraryDir, string targetDir)
        {
            try
            {
                if (!Directory.Exists(libraryDir) || FileUtils.IsSymlink(libraryDir)) return;

                Log.Info($"Replacing library mode instance in '{libraryDir}' with link to '{targetDir}'");
                using var manager = new SelfManager(libraryDir, Handler, _machineWide);
                manager.ReplaceWithLink(targetDir);
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The new deployment is already in place and the next one will try again
                Log.Warn($"Unable to remove previous Zero Install instance in '{libraryDir}'", ex);
            }
            #endregion
        }

        private void RestartCentral(string targetDir)
        {
            var startInfo = new ProcessStartInfo(Paths.Combine(
                ZeroInstallDeployment.GetBinaryDir(targetDir),
                WindowsUtils.IsWindows ? "ZeroInstall.exe" : "ZeroInstall"));

            if (!File.Exists(startInfo.FileName)) return;

            if (_machineWide)
            {
                if (WindowsUtils.IsWindows && WindowsUtils.HasUac)
                {
                    // Use indirection via explorer.exe to de-elevate
                    startInfo = new("explorer.exe", startInfo.FileName.EscapeArgument()) {UseShellExecute = false};
                }
                else
                {
                    Log.Info("Not restarting Central, since it would run as admin");
                    return;
                }
            }

            if (UnixUtils.IsMacOSX && ZeroInstallDeployment.UsesAppBundleLayout(targetDir))
            {
                // Use LaunchServices so the app gets focus
                startInfo = new("open", new[] {"-n", targetDir}.JoinEscapeArguments()) {UseShellExecute = false};
            }

            try
            {
                startInfo.Start();
            }
            #region Error handling
            catch (IOException ex)
            {
                Log.Warn("Failed to restart Central", ex);
            }
            #endregion
        }
    }
}
