// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Commands.Basic;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Trust;
using Command = ZeroInstall.Model.Command;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// A dialog box allowing the user to specify additional options for running a feed.
/// </summary>
public sealed class SelectCommandDialog : Form
{
    private readonly FeedUri _feedUri;

    private readonly ComboBox _comboBoxVersion = new() {ToolTip = Commands.Properties.Resources.OptionVersionRange};
    private readonly ComboBox _comboBoxCommand = new() {ToolTip = Commands.Properties.Resources.OptionCommand};
    private readonly Button _buttonReload = new() {Text = "⟳", Font = SystemFonts.Default(12), Width = 32, MinimumSize = new(32, 0)};
    private readonly Label _labelSummary = new() {Wrap = WrapMode.Word};
    private readonly CheckBox _checkBoxCustomize = new() {Text = Resources.Customize, ToolTip = Commands.Properties.Resources.OptionCustomize};
    private readonly CheckBox _checkBoxPin = new() {Text = Resources.PinVersion, ToolTip = Commands.Properties.Resources.OptionPin};
    private readonly CheckBox _checkBoxUnpin = new() {Text = Resources.UnpinVersion, ToolTip = Commands.Properties.Resources.OptionUnpin};
    private readonly CheckBox _checkBoxRefresh = new() {Text = Resources.Refresh, ToolTip = Commands.Properties.Resources.OptionRefresh};
    private readonly TextBox _textBoxArgs = new();
    private readonly TextBox _textBoxCommandLine = new() {ReadOnly = true};
    private readonly Button _buttonOK = new() {Text = NanoByte.Common.Properties.Resources.OK};
    private readonly Button _buttonCancel = new() {Text = Resources.Cancel};

    /// <summary>
    /// Creates a new run options dialog.
    /// </summary>
    /// <param name="feedUri">The feed to run.</param>
    public SelectCommandDialog(FeedUri feedUri)
    {
        _feedUri = feedUri ?? throw new ArgumentNullException(nameof(feedUri));

        Title = Resources.Run;
        Icon = ImageResources.Icon;
        Padding = 10;
        Maximizable = Minimizable = false;
        MinimumSize = new(320, 240);

        _buttonReload.ToolTip = Resources.Reload;
        _buttonReload.Click += buttonReload_Click;
        _comboBoxVersion.TextChanged += UpdateLabels;
        _comboBoxCommand.SelectedIndexChanged += UpdateLabels;
        _comboBoxCommand.TextChanged += UpdateLabels;
        _checkBoxCustomize.CheckedChanged += UpdateLabels;
        _checkBoxRefresh.CheckedChanged += UpdateLabels;
        _checkBoxPin.CheckedChanged += checkBoxPin_CheckedChanged;
        _checkBoxUnpin.CheckedChanged += checkBoxUnpin_CheckedChanged;
        _textBoxArgs.TextChanged += UpdateLabels;
        _buttonOK.Click += buttonOK_Click;
        _buttonCancel.Click += delegate { Close(); };

        Content = VerticalStack(8,
            new StackLayoutItem(new TableLayout
            {
                Spacing = new(6, 6),
                Rows =
                {
                    new TableRow(FieldLabel(Resources.Version), new StackLayout
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalContentAlignment = VerticalAlignment.Stretch,
                        Spacing = 6,
                        Items = {new StackLayoutItem(_comboBoxVersion, expand: true), _buttonReload}
                    }),
                    new TableRow(FieldLabel(Resources.Command), _comboBoxCommand),
                    new TableRow(new Label(), _labelSummary) {ScaleHeight = true}, // Not null, since Eto.Forms treats null cells as spacers that take up width
                    new TableRow(FieldLabel(Resources.OptionsLabel), HorizontalStack(8, _checkBoxCustomize, _checkBoxPin, _checkBoxUnpin, _checkBoxRefresh)),
                    new TableRow(FieldLabel(Resources.Arguments), _textBoxArgs)
                }
            }, expand: true),
            Group(Resources.EquivalentCommandLine, new TableLayout(_textBoxCommandLine)),
            ButtonBar(Spacer, _buttonOK, _buttonCancel));

        this.SetInitialClientSize(new(534, 281));
        UpdateLabels(this, EventArgs.Empty);

        Shown += SelectCommandDialog_Shown;
        KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Escape)
            {
                e.Handled = true;
                Close();
            }
            else if (e.KeyData == Keys.Enter && !_comboBoxVersion.HasFocus && !_comboBoxCommand.HasFocus && !_buttonCancel.HasFocus && !_buttonReload.HasFocus)
            {
                e.Handled = true;
                buttonOK_Click(this, EventArgs.Empty);
            }
        };
    }

    /// <summary>
    /// Shows the dialog non-modally.
    /// </summary>
    /// <param name="owner">The window to show the dialog on top of; <c>null</c> to show it on its own (with a taskbar button).</param>
    public void Show(Window? owner)
    {
        Owner = owner;

        if (owner == null) this.PreventPinningIfNotIntegrated();
        else ShowInTaskbar = false;

        Show();
    }

    private async void SelectCommandDialog_Shown(object? sender, EventArgs e)
    {
        try
        {
            await SolveAsync(refresh: false);
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or WebException or UnauthorizedAccessException or InvalidDataException or SignatureException or SolverException)
        {
            Log.Info($"Failed to run Solver to show Run options for {_feedUri}", ex);
        }
        catch (OperationCanceledException)
        {}
        #endregion
    }

    private async void buttonReload_Click(object? sender, EventArgs e)
    {
        try
        {
            await SolveAsync(refresh: true);
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or WebException or UnauthorizedAccessException or InvalidDataException or SignatureException or SolverException)
        {
            if (!IsDisposed) // Window might have been closed in the meantime
                Msg.Inform(this, ex.Message, MsgSeverity.Warn);
        }
        catch (OperationCanceledException)
        {}
        #endregion

        if (!IsDisposed) _comboBoxVersion.Focus();
    }

    private async Task SolveAsync(bool refresh)
    {
        using var handler = new EtoDialogTaskHandler(this);
        var services = new ServiceProvider(handler) {FeedManager = {Refresh = refresh}};
        var selections = await Task.Run(() => services.Solver.Solve(_feedUri));
        var feed = services.FeedCache.GetFeed(_feedUri);
        if (feed == null || IsDisposed) return;

        Title = Resources.Run + @" " + feed.Name;

        // Remember what the user entered so far, since refilling the lists discards it
        string? selectedVersion = _comboBoxVersion.Text;
        string? selectedCommand = GetCommand();

        _comboBoxVersion.Items.Clear();
        if (selections.MainImplementation.Candidates?.GetSuitableVersions() is {} versions)
        {
            foreach (var version in versions)
                _comboBoxVersion.Items.Add(version.ToString());
        }
        _comboBoxVersion.Text = selectedVersion;

        _comboBoxCommand.Items.Clear();
        IEnumerable<EntryPoint> entryPoints = feed.EntryPoints is [] ? [new EntryPoint {Command = Command.NameRun}] : feed.EntryPoints;
        foreach (var entryPoint in entryPoints)
        {
            _comboBoxCommand.Items.Add(new ListItem
            {
                Text = feed.GetBestName(CultureInfo.CurrentUICulture, entryPoint.Command),
                Key = entryPoint.Command,
                Tag = feed.GetBestSummary(CultureInfo.CurrentUICulture, entryPoint.Command)
            });
        }

        int commandIndex = _comboBoxCommand.Items.Select(x => x.Key).ToList().IndexOf(selectedCommand!);
        if (commandIndex == -1 && !string.IsNullOrEmpty(selectedCommand)) _comboBoxCommand.Text = selectedCommand;
        else _comboBoxCommand.SelectedIndex = Math.Max(0, commandIndex);
    }

    private void UpdateLabels(object? sender, EventArgs e)
    {
        _labelSummary.Text = (_comboBoxCommand.SelectedValue as ListItem)?.Tag as string ?? "";
        _textBoxCommandLine.Text = GetArgs().Prepend(Run.Name).Prepend("0install").JoinEscapeArguments();
    }

    private void checkBoxPin_CheckedChanged(object? sender, EventArgs e)
    {
        if (_checkBoxPin.Checked == true) _checkBoxUnpin.Checked = false;
        UpdateLabels(sender, e);
    }

    private void checkBoxUnpin_CheckedChanged(object? sender, EventArgs e)
    {
        if (_checkBoxUnpin.Checked == true) _checkBoxPin.Checked = false;
        UpdateLabels(sender, e);
    }

    private void buttonOK_Click(object? sender, EventArgs e)
    {
        CommandUtils.Start([Run.Name, "--no-wait", ..GetArgs()]);
        Close();
    }

    /// <summary>
    /// Returns the selected command, falling back to the text the user typed.
    /// </summary>
    private string? GetCommand()
        => _comboBoxCommand.SelectedValue is ListItem item && item.Text == _comboBoxCommand.Text
            ? item.Key
            : _comboBoxCommand.Text;

    /// <summary>
    /// Returns the arguments to pass to <see cref="Run"/>.
    /// </summary>
    private IEnumerable<string> GetArgs()
    {
        string? version = _comboBoxVersion.Text;
        if (!string.IsNullOrEmpty(version))
        {
            yield return "--version";
            yield return version;
        }

        string? command = GetCommand();
        if (!string.IsNullOrEmpty(command) && command != Command.NameRun)
        {
            yield return "--command";
            yield return command;
        }

        if (_checkBoxCustomize.Checked == true)
            yield return "--customize";

        if (_checkBoxPin.Checked == true)
            yield return "--pin";

        if (_checkBoxUnpin.Checked == true)
            yield return "--unpin";

        if (_checkBoxRefresh.Checked == true)
            yield return "--refresh";

        yield return _feedUri.ToStringRfc();

        foreach (string arg in ProcessUtils.SplitArguments(_textBoxArgs.Text))
            yield return arg;
    }
}
