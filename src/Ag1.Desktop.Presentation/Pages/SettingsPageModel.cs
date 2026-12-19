using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// What every Host-backed page of Settings shares: its state (loading, ready, empty, failed) said in plain words, the quiet
/// confirmation of a change saved without a Save button, and one plain sentence for any refusal. A page reads the Host through
/// <see cref="Calls"/>; nothing here holds the Host's data.
/// </summary>
public abstract partial class SettingsPageModel : ObservableObject
{
    protected SettingsPageModel(ISettingsCalls calls, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(ui);
        Calls = calls;
        Ui = ui;
    }

    /// <summary>Where the page is: loading the first time, ready, empty or failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(IsReady), nameof(IsEmpty), nameof(IsFailed))]
    public partial SettingsPageState State { get; protected set; } = SettingsPageState.Loading;

    /// <summary>Why the page could not be read, in one plain sentence; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Problem { get; protected set; } = string.Empty;

    /// <summary>The quiet word after a change was kept ("Saved"), or a plain sentence when it was not; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string Note { get; protected set; } = string.Empty;

    /// <summary>Whether a note shows.</summary>
    public bool HasNote => Note.Length > 0;

    /// <summary>Whether the page reads for the first time.</summary>
    public bool IsLoading => State == SettingsPageState.Loading;

    /// <summary>Whether the page shows what the Host holds.</summary>
    public bool IsReady => State == SettingsPageState.Ready;

    /// <summary>Whether the Host holds nothing for this page yet.</summary>
    public bool IsEmpty => State == SettingsPageState.Empty;

    /// <summary>Whether the page could not be read.</summary>
    public bool IsFailed => State == SettingsPageState.Failed;

    /// <summary>Whether this window may change what the page shows: the owner's.</summary>
    public bool CanChange => Calls.IsOwner;

    /// <summary>The Host.</summary>
    protected ISettingsCalls Calls { get; }

    /// <summary>The UI thread.</summary>
    protected IUiDispatcher Ui { get; }

    private long _read;

    /// <summary>Uses the final UI state when incoming events can change the result of a read.</summary>
    protected virtual bool EmptyAfterRead(bool empty) => empty;

    /// <summary>Reads the page again; the first read shows the loading state, later ones keep what is shown until the answer.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        long read = Interlocked.Increment(ref _read);
        try
        {
            bool empty = await ReadAsync(cancellationToken).ConfigureAwait(false);
            Ui.Post(() =>
            {
                if (read == Volatile.Read(ref _read))
                {
                    (State, Problem) = (EmptyAfterRead(empty) ? SettingsPageState.Empty : SettingsPageState.Ready, string.Empty);
                }
            });
        }
        catch (HostCallException refused)
        {
            Ui.Post(() =>
            {
                if (read == Volatile.Read(ref _read))
                {
                    (State, Problem) = (SettingsPageState.Failed, Plain(refused));
                }
            });
        }
    }

    /// <summary>The words for a refusal: the Host's own sentence, or what an older Host or a lost connection means.</summary>
    public static string Plain(HostCallException refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        if (string.Equals(refused.Code, Ag1.Domain.Errors.ErrorCodes.UnknownKindOrMethod.Value, StringComparison.Ordinal))
        {
            return "The background service on this PC is older than this window and cannot do this yet. Restart AG1 Sharp to update it.";
        }

        return refused.Code.Length == 0 || string.IsNullOrWhiteSpace(refused.Message)
            ? "The background service stopped answering. It is being reconnected."
            : refused.Message.TrimEnd('.') + ".";
    }

    /// <summary>Reads what the page shows; true when the Host holds nothing for it.</summary>
    protected abstract Task<bool> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="change"/>, then says "Saved" quietly, or the refusal in plain words; true when it was kept. The caller reads
    /// the Host's answer from what <paramref name="change"/> returns: what is shown is always the Host's.
    /// </summary>
    protected async Task<bool> SaveAsync(Func<Task> change, string done = "Saved")
    {
        ArgumentNullException.ThrowIfNull(change);
        try
        {
            await change().ConfigureAwait(false);
            Ui.Post(() => Note = done);
            return true;
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = Plain(refused));
            return false;
        }
    }

    /// <summary>Clears the note, as the page is left or another change starts.</summary>
    public void ClearNote() => Note = string.Empty;

    /// <summary>An event the Host pushed, on the connection's thread; a page that follows one posts its change to the UI.</summary>
    public virtual void OnEvent(Envelope envelope)
    {
    }
}
