// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Diagnostics;
using System.Reflection;

namespace ZeroInstall.Commands.EtoForms;

/// <summary>
/// Helpers for running GUI commands in the executable hosting this library.
/// </summary>
public static class CommandUtils
{
    /// <summary>
    /// The name of the executable that runs GUI commands, without a file extension.
    /// Defaults to the executable hosting this library. Set this if the host only offers a GUI such as Central and another executable runs the commands.
    /// </summary>
    public static string ExecutableName { get; set; } = Assembly.GetEntryAssembly()?.GetName().Name ?? "0install";

    /// <summary>
    /// Starts a GUI command and does not wait for it to complete.
    /// </summary>
    /// <param name="args">Command name with arguments to execute.</param>
    public static void Start(params string[] args)
    {
        try
        {
            GetStartInfo(args).Start();
        }
        #region Error handling
        catch (OperationCanceledException)
        {}
        catch (Exception ex) when (ex is IOException or NotAdminException)
        {
            Msg.Inform(null, ex.Message, MsgSeverity.Error);
        }
        #endregion
    }

    /// <summary>
    /// Runs a GUI command and waits for it to complete.
    /// </summary>
    /// <param name="args">Command name with arguments to execute.</param>
    /// <returns>The command's exit code.</returns>
    public static async Task<ExitCode> RunAsync(params string[] args)
    {
        try
        {
            return (ExitCode)await GetStartInfo(args).RunAsync();
        }
        #region Error handling
        catch (OperationCanceledException)
        {
            return ExitCode.UserCanceled;
        }
        catch (Exception ex) when (ex is IOException or NotAdminException)
        {
            Msg.Inform(null, ex.Message, MsgSeverity.Error);
            return (ExitCode)(-1);
        }
        #endregion
    }

    /// <summary>
    /// Runs a command elevated as administrator and waits for it to complete.
    /// </summary>
    /// <param name="args">Command name with arguments to execute.</param>
    /// <returns>The command's exit code.</returns>
    public static async Task<ExitCode> RunAsAdminAsync(params string[] args)
    {
        try
        {
            var processStartInfo = GetStartInfo(args).AsAdmin(gui: true);
            (int exitCode, string? errorMessage) = await Task.Run(processStartInfo.RunWithErrorOutput);
            if (errorMessage != null) Msg.Inform(null, errorMessage, MsgSeverity.Error);
            return (ExitCode)exitCode;
        }
        #region Error handling
        catch (OperationCanceledException)
        {
            return ExitCode.UserCanceled;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or IOException or NotAdminException)
        {
            Msg.Inform(null, ex.Message, MsgSeverity.Error);
            return (ExitCode)(-1);
        }
        #endregion
    }

    /// <summary>
    /// Starts the <see cref="ExecutableName"/> (e.g., <c>0install-win</c>) with the specified arguments.
    /// </summary>
    private static ProcessStartInfo GetStartInfo(string?[] args)
        => ProcessUtils.Assembly(ExecutableName, args.WhereNotNull().ToArray());

    /// <summary>
    /// Opens a URL or a file system path using the default application for it. Informs the user about any errors.
    /// </summary>
    /// <param name="owner">The parent window for error messages; can be <c>null</c>.</param>
    /// <param name="target">The URL or path to open.</param>
    public static void Open(Control? owner, string target)
    {
        try
        {
            Application.Instance.Open(target);
        }
        #region Error handling
        catch (Exception ex)
        {
            Msg.Inform(owner, ex.Message, MsgSeverity.Error);
        }
        #endregion
    }
}
