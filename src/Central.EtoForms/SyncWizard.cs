// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using NanoByte.Common.Net;
using NanoByte.Common.Streams;
using ZeroInstall.Commands.Desktop;
using ZeroInstall.DesktopIntegration;
using ZeroInstall.Services;
using ZeroInstall.Services.Feeds;
using ZeroInstall.Store.Configuration;

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Wizards for setting up Zero Install Sync and solving problems with it.
/// </summary>
public sealed class SyncWizard : Wizard
{
    private readonly bool _machineWide;
    private readonly bool _troubleshooting;

    private SyncWizard(bool machineWide, bool troubleshooting = false)
    {
        _machineWide = machineWide;
        _troubleshooting = troubleshooting;

        Title = Resources.SyncWizardTitle;
        Icon = ImageResources.Icon;
        this.SetInitialClientSize(new(560, 400));

        InitPages();
        Load += SyncWizard_Load;
    }

    /// <summary>
    /// Runs the Sync Setup wizard.
    /// </summary>
    /// <param name="machineWide">Configure Sync for machine-wide data instead of just for the current user.</param>
    /// <param name="owner">The parent window the displayed window is modal to; can be <c>null</c>.</param>
    public static void Setup(bool machineWide, Control? owner = null)
    {
        using var wizard = new SyncWizard(machineWide);
        if (owner == null) wizard.ShowModal();
        else wizard.ShowModal(owner);
    }

    /// <summary>
    /// Runs the Sync Troubleshooting wizard.
    /// </summary>
    /// <param name="machineWide">Configure Sync for machine-wide data instead of just for the current user.</param>
    /// <param name="owner">The parent window the displayed window is modal to; can be <c>null</c>.</param>
    public static void Troubleshooting(bool machineWide, Control? owner = null)
    {
        using var wizard = new SyncWizard(machineWide, troubleshooting: true);
        if (owner == null) wizard.ShowModal();
        else wizard.ShowModal(owner);
    }

    #region Pages
    private readonly WizardPage _pageSetupWelcome = new() {Title = Resources.SyncSetupTitle, AllowBack = false, ShowNext = false};
    private readonly WizardPage _pageServer = new() {Title = Resources.SyncServerTitle};
    private readonly WizardPage _pageRegister = new() {Title = Resources.SyncAccountTitle};
    private readonly WizardPage _pageCredentials = new() {Title = Resources.SyncAccountTitle, AllowNext = false};
    private readonly WizardPage _pageExistingCryptoKey = new() {Title = Resources.CryptoKeyTitle, AllowNext = false};
    private readonly WizardPage _pageResetCryptoKey = new() {Title = Resources.ResetCryptoKeyTitle, AllowNext = false};
    private readonly WizardPage _pageCryptoKeyChanged = new() {Title = Resources.CryptoKeyChangedTitle, AllowBack = false};
    private readonly WizardPage _pageNewCryptoKey = new() {Title = Resources.CryptoKeyTitle, AllowNext = false};
    private readonly WizardPage _pageSetupFinished = new() {Title = Resources.SyncSetupFinishedTitle, IsFinishPage = true};
    private readonly WizardPage _pageResetWelcome = new() {Title = Resources.SyncTroubleshootingTitle, AllowBack = false, ShowNext = false};
    private readonly WizardPage _pageChangeCryptoKey = new() {Title = Resources.ChangeCryptoKeyTitle, AllowNext = false};
    private readonly WizardPage _pageResetServer = new() {Title = Resources.ResetSyncServerTitle};
    private readonly WizardPage _pageResetServerFinished = new() {Title = Resources.ResetSyncServerTitle, AllowBack = false, IsFinishPage = true, ShowCancel = false};
    private readonly WizardPage _pageResetClient = new() {Title = Resources.ResetLocalDataTitle};
    private readonly WizardPage _pageResetClientFinished = new() {Title = Resources.ResetLocalDataTitle, AllowBack = false, IsFinishPage = true, ShowCancel = false};

    private readonly RadioButton _optionOfficialServer = new() {Text = Resources.SyncOfficialServer, Checked = true};
    private RadioButton _optionCustomServer = default!; // Set by InitPages(), since it needs to be grouped with _optionOfficialServer
    private RadioButton _optionFileShare = default!;
    private readonly UriTextBox _textBoxCustomServer = new() {HttpOnly = true, PlaceholderText = Resources.SyncServerUri, Enabled = false};
    private readonly TextBox _textBoxFileShare = new() {PlaceholderText = Resources.DirectoryPath, Enabled = false};
    private readonly Button _buttonFileShareBrowse = new() {Text = "...", MinimumSize = new(28, 23), Width = 28, Enabled = false};
    private readonly TextBox _textBoxUsername = new();
    private readonly PasswordBox _textBoxPassword = new();
    private readonly TextBox _textBoxCryptoKey = new();
    private readonly TextBox _textBoxCryptoKeyReset = new();
    private readonly TextBox _textBoxCryptoKeyNew = new();
    private readonly TextBox _textBoxCryptoKeyChange = new();
    private readonly TextArea _textBoxCommandLine = new() {ReadOnly = true, Wrap = false, Height = 80};

    private void InitPages()
    {
        // Pages that are not reached via a button set their predecessor's NextPage explicitly, so the order only determines the first page
        if (_troubleshooting) Pages.Add(_pageResetWelcome);
        foreach (var page in new[] {_pageSetupWelcome, _pageServer, _pageRegister, _pageCredentials, _pageExistingCryptoKey, _pageResetCryptoKey, _pageCryptoKeyChanged, _pageNewCryptoKey, _pageSetupFinished, _pageChangeCryptoKey, _pageResetServer, _pageResetServerFinished, _pageResetClient, _pageResetClientFinished})
            Pages.Add(page);
        if (!_troubleshooting) Pages.Add(_pageResetWelcome);

        _pageSetupWelcome.Content = PageLayout(
            WrappedLabel(Resources.SyncSetupWelcome),
            WrappedLabel(Resources.SyncSetupQuestion),
            BigButton(Resources.SyncSetupFirst, buttonSetupFirst_Click),
            BigButton(Resources.SyncSetupSubsequent, buttonSetupSubsequent_Click));

        _optionCustomServer = new(_optionOfficialServer) {Text = Resources.SyncCustomServer};
        _optionFileShare = new(_optionOfficialServer) {Text = Resources.SyncFileShare};
        var linkCustomServer = new LinkButton {Text = Resources.SyncCustomServerHelp};
        linkCustomServer.Click += delegate { CommandUtils.Open(this, "https://docs.0install.net/details/sync/"); };
        _buttonFileShareBrowse.ToolTip = Resources.Browse;
        _buttonFileShareBrowse.Click += buttonFileShareBrowse_Click;
        _optionOfficialServer.CheckedChanged += pageServer_InputChanged;
        _optionCustomServer.CheckedChanged += pageServer_InputChanged;
        _optionFileShare.CheckedChanged += pageServer_InputChanged;
        _textBoxCustomServer.TextChanged += pageServer_InputChanged;
        _textBoxFileShare.TextChanged += pageServer_InputChanged;
        _pageServer.Content = PageLayout(
            WrappedLabel(Resources.SyncServerInfo),
            WrappedLabel(Resources.SyncServerType),
            _optionOfficialServer,
            _optionCustomServer,
            Indented(VerticalStack(4, _textBoxCustomServer, new StackLayoutItem(linkCustomServer, HorizontalAlignment.Left))),
            _optionFileShare,
            Indented(new StackLayout
            {
                Orientation = Orientation.Horizontal,
                VerticalContentAlignment = VerticalAlignment.Center,
                Spacing = 6,
                Items = {new StackLayoutItem(_textBoxFileShare, expand: true), _buttonFileShareBrowse}
            }));
        _pageServer.Commit += pageServer_Commit;

        var linkRegister = new LinkButton {Text = Resources.SyncRegister};
        linkRegister.Click += delegate { CommandUtils.Open(this, Config.DefaultSyncServer + "register"); };
        _pageRegister.Content = PageLayout(
            WrappedLabel(Resources.SyncRegisterInfo),
            new StackLayoutItem(linkRegister, HorizontalAlignment.Left),
            WrappedLabel(Resources.SyncRegisterInfo2));
        _pageRegister.NextPage = _pageCredentials;

        _textBoxUsername.TextChanged += textBoxCredentials_TextChanged;
        _textBoxPassword.TextChanged += textBoxCredentials_TextChanged;
        _pageCredentials.Content = PageLayout(
            WrappedLabel(Resources.SyncCredentialsInfo),
            new TableLayout
            {
                Spacing = new(6, 6),
                Rows =
                {
                    new TableRow(FieldLabel(Resources.Username), new TableCell(_textBoxUsername, scaleWidth: true)),
                    new TableRow(FieldLabel(Resources.Password), _textBoxPassword)
                }
            });
        _pageCredentials.Commit += pageCredentials_Commit;

        var buttonForgotKey = new Button {Text = Resources.ForgotKey};
        buttonForgotKey.Click += delegate { NextPage(_pageResetCryptoKey, skipCommit: true); };
        _textBoxCryptoKey.TextChanged += delegate { _pageExistingCryptoKey.AllowNext = !string.IsNullOrEmpty(_textBoxCryptoKey.Text); };
        _pageExistingCryptoKey.Content = PageLayout(
            WrappedLabel(Resources.SyncExistingCryptoKey),
            KeyRow(Resources.CryptoKey, _textBoxCryptoKey, buttonForgotKey));
        _pageExistingCryptoKey.Initialize += delegate { _textBoxCryptoKey.Text = _config.SyncCryptoKey; };
        _pageExistingCryptoKey.Commit += pageExistingCryptoKey_Commit;

        _textBoxCryptoKeyReset.TextChanged += delegate { _pageResetCryptoKey.AllowNext = !string.IsNullOrEmpty(_textBoxCryptoKeyReset.Text); };
        _pageResetCryptoKey.Content = PageLayout(
            KeyRow(Resources.NewCryptoKey, _textBoxCryptoKeyReset),
            WarningLabel(Resources.SyncResetCryptoKeyWarning));
        _pageResetCryptoKey.Initialize += delegate { _textBoxCryptoKeyReset.Text = StringUtils.GeneratePassword(16); };
        _pageResetCryptoKey.Commit += pageResetCryptoKey_Commit;
        _pageResetCryptoKey.NextPage = _pageCryptoKeyChanged;

        _pageCryptoKeyChanged.Content = PageLayout(
            WrappedLabel(Resources.SyncCryptoKeyChanged),
            WrappedLabel(Resources.SyncCryptoKeyChangedHint));
        _pageCryptoKeyChanged.Initialize += pageCryptoKeyChanged_Initialize;

        _textBoxCryptoKeyNew.TextChanged += delegate { _pageNewCryptoKey.AllowNext = !string.IsNullOrEmpty(_textBoxCryptoKeyNew.Text); };
        _pageNewCryptoKey.Content = PageLayout(
            WrappedLabel(Resources.SyncNewCryptoKey),
            KeyRow(Resources.CryptoKey, _textBoxCryptoKeyNew),
            WrappedLabel(Resources.SyncNewCryptoKeyHint));
        _pageNewCryptoKey.Initialize += delegate { _textBoxCryptoKeyNew.Text = StringUtils.GeneratePassword(16); };
        _pageNewCryptoKey.Commit += delegate { _config.SyncCryptoKey = _textBoxCryptoKeyNew.Text; };
        _pageNewCryptoKey.NextPage = _pageSetupFinished;

        _pageSetupFinished.Content = PageLayout(
            WrappedLabel(Resources.SyncSetupFinished),
            Group(Resources.EquivalentCommandLine, new TableLayout(_textBoxCommandLine)));
        _pageSetupFinished.Initialize += pageSetupFinished_Initialize;
        _pageSetupFinished.Commit += pageSetupFinished_Commit;

        _pageResetWelcome.Content = PageLayout(
            WrappedLabel(Resources.SyncResetWelcome),
            BigButton(Resources.SyncChangeCryptoKey, delegate { NextPage(_pageExistingCryptoKey); }),
            BigButton(Resources.SyncResetServer, delegate { NextPage(_pageResetServer); }),
            BigButton(Resources.SyncResetClient, delegate { NextPage(_pageResetClient); }));

        _textBoxCryptoKeyChange.TextChanged += delegate { _pageChangeCryptoKey.AllowNext = !string.IsNullOrEmpty(_textBoxCryptoKeyChange.Text); };
        _pageChangeCryptoKey.Content = PageLayout(
            KeyRow(Resources.NewCryptoKey, _textBoxCryptoKeyChange),
            WarningLabel(Resources.SyncChangeCryptoKeyWarning));
        _pageChangeCryptoKey.Initialize += delegate { _textBoxCryptoKeyChange.Text = StringUtils.GeneratePassword(16); };
        _pageChangeCryptoKey.Commit += pageChangeCryptoKey_Commit;
        _pageChangeCryptoKey.NextPage = _pageCryptoKeyChanged;

        _pageResetServer.Content = PageLayout(WarningLabel(Resources.SyncResetServerWarning));
        _pageResetServer.Commit += delegate { ResetSync("server"); };
        _pageResetServer.NextPage = _pageResetServerFinished;

        _pageResetServerFinished.Content = PageLayout(
            WrappedLabel(Resources.SyncResetServerFinished),
            WrappedLabel(Resources.SyncResetServerFinishedHint));

        _pageResetClient.Content = PageLayout(WarningLabel(Resources.SyncResetClientWarning));
        _pageResetClient.Commit += delegate { ResetSync("client"); };
        _pageResetClient.NextPage = _pageResetClientFinished;

        _pageResetClientFinished.Content = PageLayout(WrappedLabel(Resources.SyncResetClientFinished));
    }

    private static Control PageLayout(params StackLayoutItem[] items)
        => VerticalStack(10, items);

    private static Control Indented(Control control)
        => new Panel {Padding = new(20, 0, 0, 4), Content = control};

    private static Control WarningLabel([Localizable(true)] string text)
    {
        var label = WrappedLabel(text);
        label.Font = SystemFonts.Bold();
        return label;
    }

    private static Control BigButton([Localizable(true)] string text, EventHandler<EventArgs> onClick)
    {
        var button = new Button {Text = text, Height = 40};
        button.Click += onClick;
        return button;
    }

    private static Control KeyRow([Localizable(true)] string label, TextBox textBox, Button? button = null)
        => new TableLayout
        {
            Spacing = new(6, 6),
            Rows = {button == null ? new TableRow(FieldLabel(label), new TableCell(textBox, scaleWidth: true)) : new TableRow(FieldLabel(label), new TableCell(textBox, scaleWidth: true), button)}
        };
    #endregion

    #region Shared
    private void Sync(SyncResetMode resetMode = SyncResetMode.None)
    {
        using var handler = new EtoDialogTaskHandler(this);
        var services = new ServiceProvider(handler);
        using var sync = new SyncIntegrationManager(_config, services.FeedManager.GetFresh, handler, _machineWide);
        sync.Sync(resetMode);
    }

    private Config _config = new();

    private void SyncWizard_Load(object? sender, EventArgs e)
    {
        try
        {
            _config = Config.Load();
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("Error loading config", ex);
            Msg.Inform(this, ex.Message, MsgSeverity.Error);
            Application.Instance.AsyncInvoke(Close);
        }
        #endregion
    }

    private bool SaveConfig()
    {
        try
        {
            _config.Save();
            return true;
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("Error saving config", ex);
            Msg.Inform(this, ex.Message, MsgSeverity.Error);
            return false;
        }
        #endregion
    }

    private HttpClient BuildHttpClient() => new()
    {
        BaseAddress = _config.SyncServer?.EnsureTrailingSlash(),
        DefaultRequestHeaders =
        {
            Authorization = new NetworkCredential(_config.SyncServerUsername, _config.SyncServerPassword).ToBasicAuth(),
            CacheControl = new() {NoCache = true}
        },
        Timeout = TimeSpan.FromSeconds(20)
    };
    #endregion

    #region pageSetupWelcome
    private bool _existingAccount;

    private void buttonSetupFirst_Click(object? sender, EventArgs e)
    {
        _existingAccount = false;
        NextPage(_pageServer);
    }

    private void buttonSetupSubsequent_Click(object? sender, EventArgs e)
    {
        _existingAccount = true;
        NextPage(_pageServer);
    }
    #endregion

    #region pageServer
    private void pageServer_InputChanged(object? sender, EventArgs e)
    {
        _textBoxCustomServer.Enabled = _optionCustomServer.Checked;
        _textBoxFileShare.Enabled = _buttonFileShareBrowse.Enabled = _optionFileShare.Checked;

        try
        {
            _pageServer.AllowNext =
                _optionOfficialServer.Checked ||
                (_optionCustomServer.Checked && !string.IsNullOrEmpty(_textBoxCustomServer.Text) && _textBoxCustomServer.IsValid) ||
                (_optionFileShare.Checked && !string.IsNullOrEmpty(_textBoxFileShare.Text) && Path.IsPathRooted(_textBoxFileShare.Text));
        }
        catch (ArgumentException)
        {
            _pageServer.AllowNext = false;
        }
    }

    private void buttonFileShareBrowse_Click(object? sender, EventArgs e)
    {
        using var dialog = new SelectFolderDialog {Directory = _textBoxFileShare.Text};
        if (dialog.ShowDialog(this) == DialogResult.Ok)
            _textBoxFileShare.Text = dialog.Directory;
    }

    private void pageServer_Commit(object? sender, CancelEventArgs e)
    {
        if (_optionOfficialServer.Checked)
        {
            _config.SyncServer = new(Config.DefaultSyncServer);
            _pageServer.NextPage = _existingAccount ? _pageCredentials : _pageRegister;
        }
        else if (_optionCustomServer.Checked)
        {
            if (_textBoxCustomServer.Uri?.Scheme != "https")
            {
                if (!Msg.YesNo(this, Resources.UnencryptedSyncServer, MsgSeverity.Warn))
                {
                    e.Cancel = true;
                    return;
                }
            }

            _config.SyncServer = new(_textBoxCustomServer.Uri!);
            _pageServer.NextPage = _pageCredentials;
        }
        else if (_optionFileShare.Checked)
        {
            try
            {
                _config.SyncServer = new(_textBoxFileShare.Text);
            }
            #region Sanity checks
            catch (UriFormatException ex)
            {
                Msg.Inform(this, ex.Message, MsgSeverity.Warn);
                e.Cancel = true;
                return;
            }
            #endregion

            _config.SyncServerUsername = "";
            _config.SyncServerPassword = "";
            _pageServer.NextPage = _existingAccount ? _pageExistingCryptoKey : _pageNewCryptoKey;
        }
        else e.Cancel = true;
    }
    #endregion

    #region pageCredentials
    private void textBoxCredentials_TextChanged(object? sender, EventArgs e)
        => _pageCredentials.AllowNext = !string.IsNullOrEmpty(_textBoxUsername.Text) && !string.IsNullOrEmpty(_textBoxPassword.Text);

    private void pageCredentials_Commit(object? sender, CancelEventArgs e)
    {
        _config.SyncServerUsername = _textBoxUsername.Text;
        _config.SyncServerPassword = _textBoxPassword.Text;

        try
        {
            using var handler = new EtoDialogTaskHandler(this);
            handler.RunTask(new ActionTask(Title, CheckCredentials));
        }
        #region Error handling
        catch (WebException ex)
        {
            Msg.Inform(this, ex.Message, MsgSeverity.Warn);
            e.Cancel = true;
            return;
        }
        catch (OperationCanceledException)
        {
            e.Cancel = true;
            return;
        }
        #endregion

        _pageCredentials.NextPage = _existingAccount ? _pageExistingCryptoKey : _pageNewCryptoKey;
    }

    private void CheckCredentials()
    {
        using var httpClient = BuildHttpClient();
        try
        {
            using var response = httpClient.Send(new(HttpMethod.Head, SyncIntegrationManager.GetAppListFileName(_machineWide)));
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new WebException(Resources.SyncCredentialsInvalid);
            response.EnsureSuccessStatusCode();
        }
        #region Error handling
        catch (HttpRequestException ex)
        {
            // Convert exception since only certain exception types are allowed
            throw ex.AsWebException();
        }
        #endregion
    }
    #endregion

    #region pageExistingCryptoKey
    private void pageExistingCryptoKey_Commit(object? sender, CancelEventArgs e)
    {
        _config.SyncCryptoKey = _textBoxCryptoKey.Text;

        try
        {
            using var handler = new EtoDialogTaskHandler(this);
            handler.RunTask(new ActionTask(Title, CheckCryptoKey));
        }
        #region Error handling
        catch (Exception ex) when (ex is WebException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Msg.Inform(this, ex.Message, MsgSeverity.Warn);
            e.Cancel = true;
            return;
        }
        catch (OperationCanceledException)
        {
            e.Cancel = true;
            return;
        }
        #endregion

        _pageExistingCryptoKey.NextPage = _troubleshooting ? _pageChangeCryptoKey : _pageSetupFinished;
    }

    private void CheckCryptoKey()
    {
        using var stream = GetAppListStream();
        try
        {
            AppList.LoadXmlZip(stream, _config.SyncCryptoKey);
        }
        #region Error handling
        catch (ZipException ex)
        {
            // Wrap exception to add context information
            if (ex.Message == "Invalid password for AES") throw new InvalidDataException(Resources.SyncCryptoKeyInvalid);
            else throw new InvalidDataException(Resources.SyncServerDataDamaged, ex);
        }
        #endregion
    }

    private Stream GetAppListStream()
    {
        if (_config.SyncServer is {IsFile: true, LocalPath: var path})
            return File.OpenRead(Path.Combine(path, SyncIntegrationManager.GetAppListFileName(_machineWide)));

        using var httpClient = BuildHttpClient();
        try
        {
            using var response = httpClient.Send(new(HttpMethod.Get, SyncIntegrationManager.GetAppListFileName(_machineWide)));
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new WebException(Resources.SyncCredentialsInvalid);
            return response.EnsureSuccessStatusCode().Content.ReadAsStream().ToMemory();
        }
        #region Error handling
        catch (HttpRequestException ex)
        {
            // Convert exception since only certain exception types are allowed
            throw ex.AsWebException();
        }
        #endregion
    }
    #endregion

    #region pageResetCryptoKey
    private void pageResetCryptoKey_Commit(object? sender, CancelEventArgs e)
    {
        _config.SyncCryptoKey = _textBoxCryptoKeyReset.Text;

        try
        {
            Sync(SyncResetMode.Server);
        }
        #region Error handling
        catch (Exception ex) when (ex is WebException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Warn("Sync crypto key reset failed", ex);
            Msg.Inform(this, ex.Message, MsgSeverity.Warn);
            e.Cancel = true;
            return;
        }
        catch (OperationCanceledException)
        {
            e.Cancel = true;
            return;
        }
        #endregion

        if (_troubleshooting)
        {
            if (!SaveConfig())
                e.Cancel = true;
        }
    }
    #endregion

    #region pageCryptoKeyChanged
    private void pageCryptoKeyChanged_Initialize(object? sender, EventArgs e)
    {
        if (_troubleshooting)
        {
            _pageCryptoKeyChanged.IsFinishPage = true;
            _pageCryptoKeyChanged.ShowCancel = false;
        }
        else
            _pageCryptoKeyChanged.NextPage = _pageSetupFinished;
    }
    #endregion

    #region pageSetupFinished
    private void pageSetupFinished_Initialize(object? sender, EventArgs e)
    {
        var commandLine = new StringBuilder();
        foreach (var (key, value) in _config.Where(x => x.Key.StartsWith("sync_") && !string.IsNullOrEmpty(x.Value)))
            commandLine.AppendLine(new[] {"0install", "config", key, value}.JoinEscapeArguments());
        _textBoxCommandLine.Text = commandLine.ToString().TrimEnd('\r', '\n');
    }

    private void pageSetupFinished_Commit(object? sender, CancelEventArgs e)
    {
        if (!SaveConfig())
        {
            e.Cancel = true;
            return;
        }

        CommandUtils.Start(_machineWide
            ? [SyncApps.Name, "--machine"]
            : [SyncApps.Name]);
    }
    #endregion

    #region pageChangeCryptoKey
    private void pageChangeCryptoKey_Commit(object? sender, CancelEventArgs e)
    {
        string oldKey = _config.SyncCryptoKey;

        void Rollback()
        {
            _config.SyncCryptoKey = oldKey;
            e.Cancel = true;
        }

        void Error(Exception ex)
        {
            Rollback();
            Log.Warn("Sync crypto key change failed", ex);
            Msg.Inform(this, ex.Message, MsgSeverity.Warn);
        }

        try
        {
            Sync();
            _config.SyncCryptoKey = _textBoxCryptoKeyChange.Text;
            Sync(SyncResetMode.Server);
        }
        #region Error handling
        catch (Exception ex) when (ex is WebException or IOException or UnauthorizedAccessException or InvalidDataException or ConflictException)
        {
            Error(ex);
            return;
        }
        catch (OperationCanceledException)
        {
            Rollback();
            return;
        }
        #endregion

        if (_troubleshooting)
        {
            if (!SaveConfig())
                e.Cancel = true;
        }
    }
    #endregion

    #region pageResetServer/Client
    private void ResetSync(string target)
        => CommandUtils.Start(_machineWide
            ? [SyncApps.Name, $"--reset={target}", "--machine"]
            : [SyncApps.Name, $"--reset={target}"]);
    #endregion
}
