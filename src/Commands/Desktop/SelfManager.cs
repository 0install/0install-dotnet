// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.Store;
using ZeroInstall.Store.Deployment;
using ZeroInstall.Store.Manifests;

#if NET
using System.Runtime.Versioning;
#endif

namespace ZeroInstall.Commands.Desktop;

/// <summary>
/// Represents a specific Zero Install instance that is to be deployed, updated or removed.
/// </summary>
/// <remarks>
/// To prevent race-conditions there may only be one maintenance class instance active at any given time.
/// This class acquires a mutex upon calling its constructor and releases it upon calling <see cref="IDisposable.Dispose"/>.
/// </remarks>
public partial class SelfManager : ManagerBase
{
    /// <summary>
    /// The name of the cross-process mutex used to signal that a maintenance operation is currently in progress.
    /// </summary>
    protected override string MutexName => "ZeroInstall.Commands.MaintenanceManager";

    /// <summary>
    /// The full path to the directory containing the Zero Install instance.
    /// </summary>
    public string TargetDir { get; }

    /// <summary>
    /// Controls whether the Zero Install instance at <see cref="TargetDir"/> should be a portable instance.
    /// </summary>
    public bool Portable { get; }

    /// <summary>
    /// Creates a new maintenance manager.
    /// </summary>
    /// <param name="targetDir">The full path to the directory containing the Zero Install instance.</param>
    /// <param name="handler">A callback object used when the user needs to be asked questions or informed about download and IO tasks.</param>
    /// <param name="machineWide">Apply operations machine-wide instead of just for the current user.</param>
    /// <param name="portable">Controls whether the Zero Install instance at <paramref name="targetDir"/> should be a portable instance.</param>
    public SelfManager(string targetDir, ITaskHandler handler, bool machineWide = false, bool portable = false)
        : base(handler, machineWide)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(targetDir)) throw new ArgumentNullException(nameof(targetDir));
        #endregion

        if (portable && machineWide) throw new ArgumentException(string.Format(Resources.ExclusiveOptions, "--portable", "--machine"), nameof(machineWide));

        TargetDir = targetDir;
        Portable = portable;

        try
        {
            AcquireMutex();
        }
        catch (TimeoutException)
        {
            throw new UnauthorizedAccessException("You can only perform one maintenance operation at a time.");
        }
    }

    /// <summary>
    /// Runs the deployment process.
    /// </summary>
    /// <param name="libraryMode">Deploy Zero Install as a library for use by other applications.</param>
    /// <exception cref="UnauthorizedAccessException">Access to a resource was denied.</exception>
    /// <exception cref="IOException">An IO operation failed.</exception>
    public void Deploy(bool libraryMode = false)
    {
        if (Portable && libraryMode) throw new ArgumentException(string.Format(Resources.ExclusiveOptions, "--portable", "--library"), nameof(libraryMode));

        if (UnixUtils.IsMacOSX)
        {
            bool targetIsAppBundle = TargetDir.TrimEnd(Path.DirectorySeparatorChar).EndsWithIgnoreCase(".app");
            if (ZeroInstallInstance.IsAppBundle && !targetIsAppBundle) throw new NotSupportedException("Deployment target must end with '.app'.");
            if (!ZeroInstallInstance.IsAppBundle && targetIsAppBundle) throw new NotSupportedException("Deployment target must not end with '.app'.");
        }

        if (libraryMode) RemoveLibraryLinkAtTarget();

        var newManifest = LoadManifest(ZeroInstallInstance.DeploymentRoot);
        var oldManifest = LoadManifest(TargetDir);

        try
        {
            MutexAcquire();

            if (!Paths.AreEqual(TargetDir, ZeroInstallInstance.DeploymentRoot))
            {
                if (MachineWide)
                    ServiceStop();

                using var clearDir = new ClearDirectory(TargetDir, oldManifest, Handler);
                using var deployDir = new DeployDirectory(ZeroInstallInstance.DeploymentRoot, newManifest, TargetDir, Handler);
                deployDir.Stage();
                clearDir.Stage();
                if (Portable) ZeroInstallDeployment.SetPortable(TargetDir, true, appBundle: ZeroInstallInstance.IsAppBundle);
                deployDir.Commit();
                clearDir.Commit();

                // Files that are not listed in the app bundle's code signature break it
                if (ZeroInstallInstance.IsAppBundle && !Portable)
                    File.Delete(Paths.Combine(TargetDir, Manifest.ManifestFile));
            }

            if (!Portable)
            {
                DesktopIntegrationApply(newManifest.TotalSize, libraryMode);
                ZeroInstallDeployment.Register(TargetDir, MachineWide, libraryMode);
            }

            MutexRelease();

            if (MachineWide)
            {
                FirewallRulesApply();
                NgenApply();
                if (ServiceInstall())
                    ServiceStart();
                TaskSchedulerApply(libraryMode);
            }
        }
        catch
        {
            MutexRelease();
            throw;
        }
    }

    /// <summary>
    /// Runs the removal process.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">Access to a resource was denied.</exception>
    /// <exception cref="IOException">An IO operation failed.</exception>
    public void Remove()
    {
        var targetManifest = LoadManifest(TargetDir);

        // Detect the layout before staging moves away the files that identify it (e.g., Info.plist)
        bool targetIsAppBundle = ZeroInstallDeployment.UsesAppBundleLayout(TargetDir);

        if (MachineWide) ServiceStop();

        try
        {
            MutexAcquire();

            if (MachineWide)
            {
                TaskSchedulerRemove();
                ServiceUninstall();
                NgenRemove();
                FirewallRulesRemove();
            }

            using (var clearDir = new ClearDirectory(TargetDir, targetManifest, Handler) {NoRestart = true})
            {
                clearDir.Stage();
                DeleteServiceLogFiles();
                if (Portable) ZeroInstallDeployment.SetPortable(TargetDir, false, appBundle: targetIsAppBundle);
#if NET
                if (UnixUtils.IsUnix && Paths.AreEqual(TargetDir, ZeroInstallInstance.DeploymentRoot))
                {
                    if (!Portable)
                    { // Must unregister in advance, because ExecCommit does not return
                        DesktopIntegrationRemove();
                        ZeroInstallDeployment.Unregister(MachineWide);
                    }
                    ExecCommit(clearDir);
                }
#endif
                clearDir.Commit();
            }

            if (!Portable)
            {
                DesktopIntegrationRemove();
                ZeroInstallDeployment.Unregister(MachineWide);
            }
        }
        finally
        {
           MutexRelease();
        }
    }

    /// <summary>
    /// Replaces the Zero Install instance at <see cref="TargetDir"/> with a symbolic link to an instance that supersedes it.
    /// This keeps existing references to the old location working, including those in the desktop integration of other users.
    /// </summary>
    /// <param name="newDir">The full path to the directory containing the new Zero Install instance.</param>
    /// <remarks>If the current process is running from <see cref="TargetDir"/>, <paramref name="newDir"/> must contain the same files, because they may still be loaded via the link.</remarks>
    /// <exception cref="UnauthorizedAccessException">Access to a resource was denied.</exception>
    /// <exception cref="IOException">An IO operation failed.</exception>
    internal void ReplaceWithLink(string newDir)
    {
        string oldDir = Paths.Combine(Path.GetDirectoryName(TargetDir)!, $".old.{Guid.NewGuid():N}");

        try
        {
            MutexAcquire();

            Directory.Move(TargetDir, oldDir);
            try
            {
                FileUtils.CreateSymlink(TargetDir, newDir);
            }
            catch
            {
                Directory.Move(oldDir, TargetDir);
                throw;
            }
            Directory.Delete(oldDir, recursive: true);
        }
        finally
        {
            MutexRelease();
        }
    }

    /// <summary>
    /// Removes a link created by <see cref="ReplaceWithLink"/> that points to <see cref="TargetDir"/>, if present.
    /// </summary>
    private void RemoveLibraryLinkToTarget()
        => RemoveLibraryLink((_, linkTarget) => Paths.AreEqual(linkTarget, TargetDir));

    /// <summary>
    /// Removes a link created by <see cref="ReplaceWithLink"/> that is located at <see cref="TargetDir"/>, if present.
    /// This prevents a new deployment from following the link.
    /// </summary>
    private void RemoveLibraryLinkAtTarget()
        => RemoveLibraryLink((path, _) => Paths.AreEqual(path, TargetDir));

    private void RemoveLibraryLink(Func<string, string, bool> predicate)
    {
#if NET
        if (!UnixUtils.IsMacOSX) return;

        string path = ZeroInstallDeployment.GetDefaultPath(MachineWide, appBundle: true, libraryMode: true);
        if (new FileInfo(path).LinkTarget is {} linkTarget && predicate(path, linkTarget))
            File.Delete(path);
#endif
    }

#if NET
    /// <summary>
    /// Replaces the current process with a shell that deletes the files <paramref name="clearDir"/> has staged for deletion.
    /// This avoids running any more managed code after the assemblies have been deleted.
    /// </summary>
    /// <exception cref="IOException">The shell could not be started. The staged changes can still be rolled back.</exception>
    /// <exception cref="UnauthorizedAccessException">The shell could not be started. The staged changes can still be rolled back.</exception>
    [SupportedOSPlatform("linux"), SupportedOSPlatform("freebsd"), SupportedOSPlatform("macos")]
    [DoesNotReturn]
    private void ExecCommit(ClearDirectory clearDir)
    {
        (Handler as ICommandHandler)?.CloseUI();

        string[] commandLine = GetDeleteCommandLine(clearDir.PendingDeletes);
        Log.Debug($"Replacing current process with shell to delete: {TargetDir}");
        UnixUtils.Exec(commandLine[0], commandLine[1..]);
    }

    /// <summary>
    /// Gets a Unix command-line that deletes files and links, and directories if they are empty.
    /// </summary>
    /// <param name="paths">The paths to delete in the order in which to delete them.</param>
    /// <returns>The command-line. Exits with <see cref="ExitCode.IOError"/> if it is unable to delete a file.</returns>
    internal static string[] GetDeleteCommandLine(IEnumerable<string> paths)
        => [
            "/bin/sh",
            "-c",
            // Not a multi-line string, because that would pick up the line endings of this source file
            "trap '' HUP INT TERM TTOU; stty echo icanon iexten isig 2>/dev/null; status=0; "
          + "for path in \"$@\"; do "
          + "if [ -d \"$path\" ] && [ ! -L \"$path\" ]; then rmdir -- \"$path\" 2>/dev/null; "
          + $"else rm -f -- \"$path\" || status={(int)ExitCode.IOError}; fi; "
          + "done; exit $status",
            "0install", // $0
            ..paths
        ];
#endif

#if NETFRAMEWORK
    /// <summary>
    /// Runs a command-line without a visible window.
    /// </summary>
    private static void RunHidden(string fileName, params string[] arguments)
    => new System.Diagnostics.ProcessStartInfo(fileName, arguments.JoinEscapeArguments())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath() // Avoid locking the current directory
        }
       .Run();
#endif
}
