// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Asks the user whether to deploy Zero Install for the current user or for all users.
/// </summary>
public sealed class DeployDialog : Dialog<bool?>
{
    private readonly Button _buttonCurrentUser = new() {Text = Resources.ForCurrentUser};
    private readonly Button _buttonAllUsers = new() {Text = Resources.ForAllUsers};
    private readonly Button _buttonCancel = new() {Text = Resources.Cancel};

    /// <summary>
    /// Creates a new deploy dialog.
    /// </summary>
    public DeployDialog()
    {
        Title = "Zero Install";
        Icon = ImageResources.Icon;
        Padding = 10;

        if (!OSUtils.IsAdmin && OSUtils.CanElevate(gui: true))
            _buttonAllUsers.AddElevationIcon();

        _buttonCurrentUser.Click += delegate { Close(false); };
        _buttonAllUsers.Click += delegate { Close(true); };
        _buttonCancel.Click += delegate { Close(null); };
        DefaultButton = _buttonCurrentUser;
        AbortButton = _buttonCancel;

        Content = VerticalStack(8,
            WrappedLabel(Resources.DeployInfo),
            ButtonBar(Spacer, _buttonCurrentUser, _buttonAllUsers, _buttonCancel));

        this.FitContentHeight(420);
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
