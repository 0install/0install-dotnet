// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Threading;

namespace ZeroInstall.Commands.EtoForms;

partial class GuiCommandHandler
{
    private readonly Lazy<FeedBranding> _branding;

    private FeedBranding Branding => _branding.Value;

    private readonly object _brandingLock = new();

    private bool _brandingDisposed;

    /// <summary>
    /// Returns <see cref="Branding"/> only if it is safe to access; <c>null</c> otherwise.
    /// </summary>
    private FeedBranding? TryGetBranding()
    {
        lock (_brandingLock)
        {
            // Skipped while the branding is still being loaded, because loading it writes to the Log itself and re-entering the Lazy<> from a Log.Handler would dead-lock
            if (!_branding.IsValueCreated) return null;

            // Skipped after disposal, because a Log.Handler may still be running on other threads
            if (_brandingDisposed) return null;

            return Branding;
        }
    }

    private readonly EtoFormDispatcher<ProgressForm> _form;

    /// <summary>The form wrapped by <see cref="_form"/>, once created and until closed. Only access on the UI thread.</summary>
    private ProgressForm? _progressForm;

    /// <summary>
    /// Creates the <see cref="ProgressForm"/>. Must be called on the UI thread.
    /// </summary>
    private ProgressForm CreateForm()
    {
        var form = new ProgressForm(Branding, GetTrayIcon(Branding), CancellationTokenSource);
        form.Closed += delegate
        {
            _progressForm = null;

            // Keep the tray icon around if a notification is still being shown on it
            if (DateTime.UtcNow >= _notificationHideAt) _trayIcon?.Hide();
        };
        return _progressForm = form;
    }

    private void ShowForm(Action<ProgressForm> action) => _form.Post(form =>
    {
        ShowOnce(form);
        action(form);
    });

    private T ShowForm<T>(Func<ProgressForm, T> action) => _form.Post(form =>
    {
        ShowOnce(form);
        return action(form);
    });

    private bool _shown;

    private void ShowOnce(ProgressForm form)
    {
        if (_shown) return;
        _shown = true;

        if (Background) form.ShowTrayIcon();
        else form.Show();
    }

    /// <summary>
    /// Indicates that a dialog has been shown. The user is interacting with this process then, so questions should not be deferred to the tray icon.
    /// </summary>
    /// <remarks>Only access this on the GUI thread.</remarks>
    private bool _dialogShown;

    private void SwitchToDialog(Func<Dialog> buildDialog) => _form.Post(form =>
    {
        using var dialog = PrepareWindow(form, buildDialog());
        dialog.ShowModal();
    });

    private bool SwitchToDialog(Func<Dialog<bool>> buildDialog) => _form.Post(form =>
    {
        using var dialog = PrepareWindow(form, buildDialog());
        return dialog.ShowModal();
    });

    /// <summary>
    /// Hides the progress form and shows a non-modal window instead. Blocks until the window is closed.
    /// </summary>
    private void SwitchToWindow(Func<Form> buildWindow)
    {
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = _form.Post(form =>
        {
            var window = PrepareWindow(form, buildWindow());
            window.Closed += delegate
            {
                closed.TrySetResult(true);
                Application.Instance.AsyncInvoke(window.Dispose);
            };
            window.Show();
            return window;
        });

        using (CancellationToken.Register(() => Application.Instance.AsyncInvoke(window.Close)))
            closed.Task.Wait(CancellationToken);
    }

    private T PrepareWindow<T>(ProgressForm form, T window) where T : Window
    {
        _dialogShown = true;

        // The progress form is hidden while the window is shown, so the window needs a taskbar button of its own
        window.ShowInTaskbar = true;
        if (Branding.Icon != null) window.Icon = Branding.Icon;

        window.LoadComplete += delegate { window.CenterOnScreen(); }; // No owner to center on, final size is known
        window.Shown += delegate { form.Visible = false; };
        return window;
    }

    public GuiCommandHandler()
    {
        _branding = new(() => new(FeedUri));
        _form = new(CreateForm);
    }

    public override void Dispose()
    {
        try
        {
            _form.Dispose(); // Before disposing the notifications, since the form uses the same tray icon
            DisposeNotifications();

            lock (_brandingLock)
            {
                _brandingDisposed = true;
                if (_branding.IsValueCreated) Branding.Dispose();
            }
        }
        finally
        {
            base.Dispose();
        }
    }
}
