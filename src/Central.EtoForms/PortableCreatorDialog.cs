// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Commands.Desktop;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Creates a portable version of Zero Install in a directory chosen by the user.
/// </summary>
public sealed class PortableCreatorDialog : Dialog
{
    private readonly TextBox _textBoxTarget = new() {PlaceholderText = Resources.TargetDirectory};
    private readonly Button _buttonBrowse = new() {Text = "...", MinimumSize = new(28, 23), Width = 28};
    private readonly TextBox _textBoxCommandLine = new() {ReadOnly = true};
    private readonly Button _buttonDeploy = new() {Text = Resources.Deploy, Enabled = false};
    private readonly Button _buttonCancel = new() {Text = Resources.Cancel};

    /// <summary>
    /// Creates a new portable creator dialog.
    /// </summary>
    public PortableCreatorDialog()
    {
        Title = Resources.PortableCreatorTitle;
        Icon = ImageResources.Icon;
        Padding = 10;

        _buttonBrowse.ToolTip = Resources.Browse;
        _buttonBrowse.Click += buttonBrowse_Click;
        _textBoxTarget.TextChanged += textBoxTarget_TextChanged;
        _buttonDeploy.Click += buttonDeploy_Click;
        _buttonCancel.Click += delegate { Close(); };
        DefaultButton = _buttonDeploy;
        AbortButton = _buttonCancel;

        Content = VerticalStack(8,
            WrappedLabel(Resources.PortableCreatorInfo),
            new StackLayout
            {
                Orientation = Orientation.Horizontal,
                VerticalContentAlignment = VerticalAlignment.Center,
                Spacing = 6,
                Items = {new StackLayoutItem(_textBoxTarget, expand: true), _buttonBrowse}
            },
            WrappedLabel(Resources.PortableCreatorInfo2),
            Group(Resources.EquivalentCommandLine, new TableLayout(_textBoxCommandLine)),
            ButtonBar(Spacer, _buttonDeploy, _buttonCancel));

        this.FitContentHeight(450);
    }

    /// <summary>
    /// Shows the dialog modally.
    /// </summary>
    /// <param name="owner">The window to show the dialog on top of.</param>
    public static void Show(Control owner)
    {
        using var dialog = new PortableCreatorDialog();
        dialog.ShowModal(owner);
    }

    private void buttonBrowse_Click(object? sender, EventArgs e)
    {
        using var dialog = new SelectFolderDialog {Directory = _textBoxTarget.Text};
        if (dialog.ShowDialog(this) == DialogResult.Ok)
            _textBoxTarget.Text = dialog.Directory;

        _textBoxTarget.Focus();
    }

    private void textBoxTarget_TextChanged(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_textBoxTarget.Text))
        {
            _buttonDeploy.Enabled = false;
            _textBoxCommandLine.Text = "";
        }
        else
        {
            _buttonDeploy.Enabled = true;
            _textBoxCommandLine.Text = new[] {"0install", Self.Name, Self.Deploy.Name, "--portable", _textBoxTarget.Text}.JoinEscapeArguments();
        }
    }

    private async void buttonDeploy_Click(object? sender, EventArgs e)
    {
        string target = _textBoxTarget.Text;
        try
        {
            if (Directory.Exists(target) && Directory.GetFileSystemEntries(target).Length != 0)
            {
                if (!Msg.YesNo(this, string.Format(Resources.PortableDirNotEmptyAsk, target), MsgSeverity.Warn))
                    return;
            }
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Msg.Inform(this, ex.Message, MsgSeverity.Warn);
            return;
        }
        #endregion

        Content.Enabled = false;
        await CommandUtils.RunAsync(Self.Name, Self.Deploy.Name, "--portable", target, "--restart-central");
        Close();
    }
}
