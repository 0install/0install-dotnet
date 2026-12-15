// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using System.Security;
using NanoByte.Common.Native;
using NanoByte.Common.Net;
using NDesk.Options;
using ZeroInstall.Services.Executors;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Implementations;
using ZeroInstall.Store.Trust;

namespace ZeroInstall.Bootstrap;

/// <summary>
/// Provides utility methods for application entry points.
/// </summary>
public static class ProgramUtils
{
    /// <summary>
    /// Common initialization code to be called by every Bootstrap executable right after startup.
    /// </summary>
    public static void Init()
    {
        ProcessUtils.SanitizeEnvironmentVariables();
        NetUtils.ApplyProxy();
    }

    /// <summary>
    /// Executes the bootstrap process controlled by command-line arguments.
    /// </summary>
    /// <param name="args">The command-line arguments to handle.</param>
    /// <param name="handler">A callback object used when the the user needs to be asked questions or informed about download and IO tasks.</param>
    /// <returns>The exit status code to end the process with.</returns>
    public static ExitCode Run(string[] args, IBootstrapHandler handler)
    {
        try
        {
#if NETFRAMEWORK
            if (RegistryUtils.GetDword(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release") < 528040)
                throw new IOException("Please download and install .NET Framework 4.8 or later: https://dotnet.microsoft.com/en-us/download/dotnet-framework");
#endif

            return new BootstrapProcess(handler).Execute(args);
        }
        #region Error handling
        catch (OperationCanceledException)
        {
            return ExitCode.UserCanceled;
        }
        catch (Exception ex) when (ex is OptionException or FormatException)
        {
            handler.Error(ex);
            return ExitCode.InvalidArguments;
        }
        catch (WebException ex)
        {
            handler.Error(ex);
            return ExitCode.WebError;
        }
        catch (NotAdminException ex) when (!OSUtils.IsAdmin && OSUtils.CanElevate(handler.IsGui) && CanRelaunchAsAdmin(handler))
        {
            Log.Info("Elevating to admin", ex);
            try
            {
                return (ExitCode)GetStartInfo(args).AsAdmin(handler.IsGui).Run();
            }
            catch (NotAdminException ex2)
            { // User not authorized to elevate
                handler.Error(ex2);
                return ExitCode.AccessDenied;
            }
            catch (IOException ex2)
            {
                handler.Error(ex2);
                return ExitCode.IOError;
            }
            catch (OperationCanceledException)
            {
                return ExitCode.UserCanceled;
            }
        }
        catch (NotSupportedException ex)
        {
            handler.Error(ex);
            return ExitCode.NotSupported;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            handler.Error(ex);
            return ExitCode.IOError;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException)
        {
            handler.Error(ex);
            return ExitCode.AccessDenied;
        }
        catch (InvalidDataException ex)
        {
            handler.Error(ex);
            return ExitCode.InvalidData;
        }
        catch (SignatureException ex)
        {
            handler.Error(ex);
            return ExitCode.InvalidSignature;
        }
        catch (DigestMismatchException ex)
        {
            Log.Info(ex.LongMessage);
            handler.Error(ex);
            return ExitCode.DigestMismatch;
        }
        catch (SolverException ex)
        {
            handler.Error(ex);
            return ExitCode.SolverError;
        }
        catch (ExecutorException ex)
        {
            handler.Error(ex);
            return ExitCode.ExecutorError;
        }
        #endregion
    }

    /// <summary>
    /// Indicates whether the current executable can be relaunched elevated to admin.
    /// </summary>
    private static bool CanRelaunchAsAdmin(IBootstrapHandler handler)
        => WindowsUtils.IsWindows
            ? handler.IsGui // On Windows only GUIs should elevate, since an elevated console app opens a new console window
            : UnixUtils.IsMacOSX || !handler.IsGui; // On macOS GUIs can run as root; on Linux only CLIs should elevate, since GUI apps cannot run as root.

    /// <summary>
    /// Creates a <see cref="ProcessStartInfo"/> for launching another instance of the current executable.
    /// </summary>
    /// <param name="args">The command-line arguments to pass to the executable.</param>
    public static ProcessStartInfo GetStartInfo(params string[] args)
        => new(ExePath, args.JoinEscapeArguments()) {UseShellExecute = false};

    /// <summary>
    /// The full path of the executable of the current process.
    /// </summary>
    internal static string ExePath => Process.GetCurrentProcess().MainModule!.FileName;
}
