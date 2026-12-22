// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// A bar at the top of a window to show a message the user can click on.
/// </summary>
internal sealed class NotificationBar : Panel
{
    private readonly LinkButton _linkMessage = new();

    private Action? _clickHandler;

    public NotificationBar()
    {
        Visible = false;
        Height = 30;
        BackgroundColor = Color.FromRgb(0xFFFFE1); // Same as SystemColors.Info on Windows
        Padding = new(8, 0, 4, 0);

        _linkMessage.Click += delegate { _clickHandler?.Invoke(); };

        Content = new StackLayout
        {
            Orientation = Orientation.Horizontal,
            VerticalContentAlignment = VerticalAlignment.Center,
            Items = {new StackLayoutItem(_linkMessage, expand: true)}
        };
    }

    /// <summary>
    /// Shows the notification bar.
    /// </summary>
    /// <param name="message">The message to display.</param>
    /// <param name="clickHandler">A callback to execute when the message is clicked.</param>
    public void ShowMessage([Localizable(true)] string message, Action clickHandler)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(message)) throw new ArgumentNullException(nameof(message));
        #endregion

        _clickHandler = clickHandler ?? throw new ArgumentNullException(nameof(clickHandler));
        _linkMessage.Text = message;
        Visible = true;
    }
}
