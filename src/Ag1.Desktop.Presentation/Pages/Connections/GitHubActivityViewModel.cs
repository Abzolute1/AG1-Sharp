using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Settings → GitHub → Recent activity (2026-12-03): the last things models did on GitHub, newest first (<c>github.activity.list</c>),
/// ten at first and up to two hundred on "Show all", and Clear, which the owner confirms in place before <c>github.activity.clear</c>
/// empties the record. Only the owner's window reads or clears it.
/// </summary>
public sealed partial class GitHubActivityViewModel : ObservableObject
{
    /// <summary>How many entries show at first.</summary>
    public const int First = 10;

    /// <summary>How many entries "Show all" brings into the page.</summary>
    public const int All = 200;

    private readonly ISettingsCalls _calls;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly Action<string> _note;
    private int _version;

    public GitHubActivityViewModel(ISettingsCalls calls, IUiDispatcher ui, TimeProvider time, Action<string> note)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(note);
        (_calls, _ui, _time, _note) = (calls, ui, time, note);
    }

    /// <summary>The entries shown, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountLine), nameof(CanShowAll), nameof(CanClear))]
    public partial IReadOnlyList<GitHubActivityRow> Rows { get; private set; } = [];

    /// <summary>How many entries the record holds.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountLine), nameof(CanShowAll), nameof(CanClear))]
    public partial int Total { get; private set; }

    /// <summary>The most entries the record keeps.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountLine))]
    public partial int Kept { get; private set; }

    /// <summary>Whether the record was read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountLine))]
    public partial bool Read { get; private set; }

    /// <summary>Whether "Show all" was chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowAll))]
    public partial bool ShowingAll { get; private set; }

    /// <summary>Whether Clear waits for the owner to confirm it.</summary>
    [ObservableProperty]
    public partial bool ConfirmingClear { get; private set; }

    /// <summary>Whether this window reads and clears the record: the owner's.</summary>
    public bool CanChange => _calls.IsOwner;

    /// <summary>Whether "Show all" is offered: more entries are kept than shown.</summary>
    public bool CanShowAll => !ShowingAll && Total > Rows.Count;

    /// <summary>Whether Clear is offered: the owner's window, and something to clear.</summary>
    public bool CanClear => CanChange && Total > 0;

    /// <summary>The quiet line under the list.</summary>
    public string CountLine => !Read
        ? string.Empty
        : Total == 0
            ? "Nothing yet. What models do on GitHub is listed here, newest first."
            : "Showing " + Rows.Count.ToString(CultureInfo.InvariantCulture) + " of " + Total.ToString(CultureInfo.InvariantCulture) + ". AG1 Sharp keeps the last " + Kept.ToString(CultureInfo.InvariantCulture) + ".";

    /// <summary>The words of the confirmation.</summary>
    public static string ClearQuestion => "Clear the record of what models did on GitHub? This cannot be undone. GitHub keeps its own history.";

    /// <summary>Reads the newest entries: ten, or all when "Show all" was chosen.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (!CanChange)
        {
            return;
        }

        int version = Interlocked.Increment(ref _version);
        try
        {
            GitHubActivityBody read = await _calls.CallAsync<GitHubActivityListBody, GitHubActivityBody>(GitHubMethods.ActivityList, new GitHubActivityListBody(Limit: ShowingAll ? All : First), cancellationToken).ConfigureAwait(false);
            Publish(read, version);
        }
        catch (HostCallException refused)
        {
            if (version == Volatile.Read(ref _version))
            {
                _note(SettingsPageModel.Plain(refused));
            }
        }
    }

    private void Publish(GitHubActivityBody read, int version)
    {
        DateTimeOffset now = _time.GetUtcNow();
        GitHubActivityRow[] rows = [.. read.Entries.Select(entry => GitHubActivityRow.Of(entry, now, _time.LocalTimeZone))];
        _ui.Post(() =>
        {
            if (version == Volatile.Read(ref _version))
            {
                (Rows, Total, Kept, Read) = (rows, read.Total, read.Kept, true);
            }
        });
    }

    /// <summary>Brings up to <see cref="All"/> entries into the page.</summary>
    public Task ShowAllAsync(CancellationToken cancellationToken)
    {
        _ui.Post(() => ShowingAll = true);
        return LoadAsync(cancellationToken);
    }

    /// <summary>Asks the owner to confirm Clear.</summary>
    public void AskClear()
    {
        if (CanClear)
        {
            ConfirmingClear = true;
        }
    }

    /// <summary>Keeps the record: the confirmation closes.</summary>
    public void Keep() => ConfirmingClear = false;

    /// <summary>Empties the record once the owner confirmed it; true when the Host did.</summary>
    public async Task<bool> ClearAsync(CancellationToken cancellationToken)
    {
        if (!CanChange || !ConfirmingClear)
        {
            return false;
        }

        int version = Interlocked.Increment(ref _version);
        _ui.Post(() => ConfirmingClear = false);
        try
        {
            GitHubActivityBody cleared = await _calls.CallAsync<EmptyBody, GitHubActivityBody>(GitHubMethods.ActivityClear, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            Publish(cleared, version);
            _ui.Post(() =>
            {
                if (version == Volatile.Read(ref _version))
                {
                    ShowingAll = false;
                    _note("Cleared. New activity is listed here from now on.");
                }
            });
            return true;
        }
        catch (Exception refused) when (refused is HostCallException or IOException or ObjectDisposedException)
        {
            if (version == Volatile.Read(ref _version))
            {
                _note(refused is HostCallException host ? SettingsPageModel.Plain(host) : "Could not confirm whether activity was cleared. Reconnect to check.");
            }
            return false;
        }
    }

    /// <summary>Forgets what was shown, as the connection goes.</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _version);
        (Rows, Total, Read, ShowingAll, ConfirmingClear) = ([], 0, false, false, false);
    }
}
