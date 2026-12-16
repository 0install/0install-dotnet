// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Native;
using ZeroInstall.Commands.Basic;
using ZeroInstall.Services;
using ZeroInstall.Store.Feeds;
using ZeroInstall.Store.Implementations;
using ZeroInstall.Store.ViewModel;

namespace ZeroInstall.Commands.EtoForms;

/// <summary>
/// Displays the content of caches (<see cref="IFeedCache"/> and <see cref="IImplementationStore"/>) in a combined tree view.
/// </summary>
public sealed class StoreManageForm : Form
{
    private readonly FilteredTreeView<CacheNodeWithContextMenu> _treeView = new() {CheckBoxes = true};
    private readonly PropertyEditor _propertyEditor = new() {ReadOnly = true};
    private readonly TextBox _textCurrentSize = new() {ReadOnly = true, Text = "-"};
    private readonly TextBox _textCheckedSize = new() {ReadOnly = true, Text = "-"};
    private readonly TextBox _textTotalSize = new() {ReadOnly = true, Text = "-"};
    private readonly Label _labelLoading = new() {Text = Resources.Loading, Visible = false};
    private readonly Button _buttonVerify = new() {Text = Resources.VerifyEntries, Enabled = false};
    private readonly Button _buttonRemove = new() {Text = Resources.RemoveEntries, Enabled = false};
    private readonly Button _buttonRefresh = new() {Text = Resources.Refresh};
    private readonly Button _buttonClose = new() {Text = Resources.Close};

    private readonly EtoDialogTaskHandler _handler;

    internal ServiceProvider Services { get; }

    /// <summary>
    /// Creates a new store management window.
    /// </summary>
    /// <param name="nodes">The initial nodes to show.</param>
    /// <exception cref="IOException">There was a problem accessing a configuration file or one of the stores.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to a configuration file or one of the stores was not permitted.</exception>
    public StoreManageForm(IReadOnlyList<CacheNode> nodes)
    {
        Splitter splitter;
        Title = Resources.StoreManageTitle;
        Padding = 10;
        Resizable = true;
        MinimumSize = new(500, 350);
        this.PreventPinningIfNotIntegrated();

        if (Locations.IsPortable) Title += @" - " + Commands.Properties.Resources.PortableMode;

        this.SetInitialClientSize(new(780, 480));
        Shown += delegate { RefreshList(nodes); };

        _treeView.SelectedEntryChanged += OnSelectedEntryChanged;
        _treeView.CheckedEntriesChanged += OnCheckedEntriesChanged;

        _buttonVerify.Click += buttonVerify_Click;
        _buttonRemove.Click += buttonRemove_Click;
        _buttonRefresh.Click += delegate { RefreshList(); };
        _buttonClose.Click += delegate { Close(); };

        Content = VerticalStack(8,
            new StackLayoutItem(splitter = new Splitter
            {
                Orientation = Orientation.Horizontal,
                FixedPanel = SplitterFixedPanel.Panel2,
                Position = 460,
                Panel1 = _treeView,
                Panel2 = new Panel
                {
                    Padding = new(8, 0, 0, 0),
                    Content = VerticalStack(8,
                        new StackLayoutItem(_propertyEditor, expand: true),
                        new TableLayout
                        {
                            Spacing = new(6, 4),
                            Rows =
                            {
                                new TableRow(FieldLabel(Resources.CurrentEntrySize), new TableCell(_textCurrentSize, scaleWidth: true)),
                                new TableRow(FieldLabel(Resources.CheckedEntriesSize), _textCheckedSize),
                                new TableRow(FieldLabel(Resources.TotalSize), _textTotalSize)
                            }
                        })
                }
            }, expand: true),
            ButtonBar(_buttonVerify, _buttonRemove, _labelLoading, Spacer, _buttonRefresh, _buttonClose));
        Maximizable = Minimizable = true; // Set after Content to avoid flickering
        LoadComplete += delegate { splitter.Position = 460; }; // Fixed panel would otherwise keep the width it got before the client size was applied

        _handler = new(this);
        Services = new ServiceProvider(_handler);
    }

    /// <inheritdoc/>
    protected override void OnClosed(EventArgs e)
    {
        _handler.Dispose();
        base.OnClosed(e);
    }

    /// <summary>
    /// Fills the <see cref="_treeView"/> with entries.
    /// </summary>
    internal void RefreshList(IReadOnlyList<CacheNode>? nodes = null)
    {
        _labelLoading.Visible = true;

        try
        {
            nodes ??= new CacheNodeBuilder(Services.Handler, Services.FeedCache, Services.ImplementationStore).Build();
            _treeView.Nodes = new NamedCollection<CacheNodeWithContextMenu>(nodes.Select(x => new CacheNodeWithContextMenu(this, x)));
            _textTotalSize.Text = nodes.Sum(x => x.Size).FormatBytes(CultureInfo.CurrentCulture);

            OnCheckedEntriesChanged(null, EventArgs.Empty);
        }
        #region Error handling
        catch (OperationCanceledException) {}
        catch (Exception ex) when (ex is ImplementationNotFoundException or IOException or UnauthorizedAccessException)
        {
            Msg.Inform(this, ex.Message, MsgSeverity.Error);
        }
        #endregion

        _labelLoading.Visible = false;
    }

    private void OnSelectedEntryChanged(object? sender, EventArgs e)
    {
        var node = _treeView.SelectedEntry?.InnerNode;
        _propertyEditor.SelectedObject = node;
        _textCurrentSize.Text = node?.Size.FormatBytes(CultureInfo.CurrentCulture) ?? "-";
    }

    private void OnCheckedEntriesChanged(object? sender, EventArgs e)
    {
        _buttonVerify.RemoveElevationIcon();
        _buttonRemove.RemoveElevationIcon();

        if (_treeView.CheckedEntries.Count == 0)
        {
            _buttonVerify.Enabled = _buttonRemove.Enabled = false;
            _textCheckedSize.Text = @"-";
        }
        else
        {
            _buttonVerify.Enabled = _treeView.CheckedEntries.Any(x => x.InnerNode is ImplementationNode);
            _buttonRemove.Enabled = true;
            if (_treeView.CheckedEntries.Any(x => IsInReadOnlyStore(x.InnerNode)))
            {
                _buttonVerify.AddElevationIcon();
                _buttonRemove.AddElevationIcon();
            }
            _textCheckedSize.Text = _treeView.CheckedEntries
                                             .Select(x => x.InnerNode)
                                             .Sum(x => x.Size)
                                             .FormatBytes(CultureInfo.CurrentCulture);
        }
    }

    /// <summary>
    /// Determines whether a node is an implementation located in a read-only implementation store, so removing or verifying it requires elevation.
    /// </summary>
    private bool IsInReadOnlyStore(CacheNode node)
    {
        if (node is not ImplementationNode) return false;

        var stores = Services.ImplementationStore is CompositeImplementationStore composite ? composite.Stores : [Services.ImplementationStore];
        return Path.GetDirectoryName(Path.GetFullPath(node.Path)) is {} storePath
            && stores.Any(x => x is { Kind: ImplementationStoreKind.ReadOnly, Path: not null } && Paths.AreEqual(Path.GetFullPath(x.Path), storePath));
    }

    private async void buttonRemove_Click(object? sender, EventArgs e)
    {
        if (!Msg.YesNo(this, string.Format(Commands.Properties.Resources.DeleteCheckedEntries, _treeView.CheckedEntries.Count), MsgSeverity.Warn)) return;

        await ProcessCheckedEntriesAsync(StoreMan.Remove.Name, x => x.Remove());
        RefreshList();
    }

    private async void buttonVerify_Click(object? sender, EventArgs e)
    {
        if (await ProcessCheckedEntriesAsync(StoreMan.Verify.Name, x => x.Verify()))
            RefreshList(); // Elevated process may have removed damaged implementations
    }

    /// <summary>
    /// Applies an action to all checked entries. Hands implementations in read-only stores to an elevated <c>store</c> sub-command instead, if possible.
    /// </summary>
    /// <param name="subCommand">The name of the <see cref="StoreMan"/> sub-command to run elevated. Must accept one or more digests.</param>
    /// <param name="action">The action to apply directly.</param>
    /// <returns><c>true</c> if an elevated process ran; <c>false</c> otherwise.</returns>
    private async Task<bool> ProcessCheckedEntriesAsync(string subCommand, Action<CacheNodeWithContextMenu> action)
    {
        var nodes = _treeView.CheckedEntries.ToList();
        var elevatedNodes = !OSUtils.IsAdmin && OSUtils.CanElevate(gui: true)
            ? nodes.Where(x => IsInReadOnlyStore(x.InnerNode)).ToList()
            : [];

        // Run actions that don't require elevation first
        try
        {
            foreach (var node in nodes.Except(elevatedNodes))
                action(node);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (elevatedNodes.Count == 0) return false;

        // Disable buttons while elevated actions are running in child process
        _buttonVerify.Enabled = _buttonRemove.Enabled = _buttonRefresh.Enabled = false;

        try
        {
            var exitCode = await CommandUtils.RunAsAdminAsync([
                StoreMan.Name, subCommand,
                ..elevatedNodes.Select(x => ((ImplementationNode)x.InnerNode).Digest).WhereNotNull()
            ]);
            return exitCode != ExitCode.UserCanceled;
        }
        finally
        {
        	// Reactivate buttons after the elevated process closes
            _buttonVerify.Enabled = _buttonRemove.Enabled = _buttonRefresh.Enabled = true;
        }
    }
}
