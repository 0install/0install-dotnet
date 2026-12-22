// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.Commands;
using ZeroInstall.Commands.Desktop;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Asks the user whether and where to deploy Zero Install.
/// </summary>
public sealed class DeployDialog : Dialog<bool?>
{
    private readonly Button _buttonDeploy = new();
    private readonly Button _buttonCancel = new() {Text = Resources.Cancel};

    /// <summary>
    /// Creates a new deploy dialog.
    /// </summary>
    public DeployDialog()
    {
        Title = "Zero Install";
        Icon = ImageResources.Icon;
        Padding = 10;

        bool machineWide = Self.Deploy.IsUnregisteredInMachineWideDefault;
        _buttonDeploy.Text = machineWide ? Resources.ForAllUsers : Resources.ForCurrentUser;
        if (machineWide && !OSUtils.IsAdmin && OSUtils.CanElevate(gui: true))
            _buttonDeploy.AddElevationIcon();

        _buttonDeploy.Click += delegate { Close(machineWide); };
        _buttonCancel.Click += delegate { Close(null); };
        DefaultButton = _buttonDeploy;
        AbortButton = _buttonCancel;

        Content = VerticalStack(8,
            WrappedLabel(machineWide ? Resources.DeployInfoMachineWide : Resources.DeployInfo),
            WrappedLabel(string.Join(Environment.NewLine, GetSteps(machineWide).Select(step => "- " + step))),
            ButtonBar(Spacer, _buttonDeploy, _buttonCancel));

        this.FitContentHeight(450);
    }

    /// <summary>
    /// Describes the changes <see cref="Self.Deploy"/> will make to the system.
    /// </summary>
    private static IEnumerable<string> GetSteps(bool machineWide)
    {
        string targetDir = Self.Deploy.GetDefaultTargetDir(machineWide);
        yield return string.Format(
            Paths.AreEqual(targetDir, ZeroInstallInstance.DeploymentRoot) ? Resources.DeployInfoKeep
            : Directory.Exists(targetDir) ? Resources.DeployInfoReplace
            : Resources.DeployInfoCopy,
            targetDir);

        if (WindowsUtils.IsWindows)
        {
            yield return Resources.DeployInfoStartMenu;
            yield return Resources.DeployInfoPath;
            yield return Resources.DeployInfoInstalledApps;
        }
        else
        {
            // On macOS, app bundles show up without a separate menu entry
            if (!UnixUtils.IsMacOSX) yield return Resources.DeployInfoAppMenu;
            yield return machineWide ? Resources.DeployInfoAliases : Resources.DeployInfoAliasesProfile;
        }
    }

    /// <summary>
    /// Shows the dialog modally.
    /// </summary>
    /// <param name="owner">The window to show the dialog on top of.</param>
    /// <returns><c>false</c> to deploy for the current user, <c>true</c> to deploy for all users (machine-wide), <c>null</c> if the user canceled.</returns>
    public static bool? Show(Control owner)
    {
        using var dialog = new DeployDialog();
        return dialog.ShowModal(owner);
    }
}
