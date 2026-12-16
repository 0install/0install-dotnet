// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Like <see cref="SilentTaskHandler"/> but with <see cref="Msg"/> for <see cref="ITaskHandler.Ask"/>.
/// </summary>
/// <param name="owner">The parent window owning the handler.</param>
[MustDisposeResource]
public class MinimalTaskHandler(Control owner) : EtoTaskHandlerBase
{
    /// <inheritdoc/>
    protected override bool AskInteractive(string question, bool defaultAnswer)
    {
        Log.Debug($"Question: {question}");
        bool result = Application.Instance.Invoke(() => Msg.YesNo(owner, question, MsgSeverity.Info));
        Log.Debug($"Answer: {result}");
        return result;
    }

    /// <summary>
    /// Cancels currently running <see cref="ITask"/>s.
    /// </summary>
    public void Cancel()
        => CancellationTokenSource.Cancel();

    /// <inheritdoc/>>
    public override void Dispose()
    {
        // NOTE: Does not dispose CancellationTokenSource, because background tasks may still read CancellationToken after owning window has closed.

        Log.Handler -= LogHandler;
    }
}
