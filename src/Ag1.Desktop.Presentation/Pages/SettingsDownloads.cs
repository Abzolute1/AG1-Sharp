using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Reconciles an authoritative list with progress delivered while that list was in flight.</summary>
internal sealed class SettingsDownloads(string kind, ISettingsCalls calls, IUiDispatcher ui, Action<DownloadBody> ready, Action changed, Action<string> note)
{
    private readonly Dictionary<string, long> _changes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _finished = new(StringComparer.Ordinal);
    private long _clock;
    private long _read;
    private readonly Lock _reads = new();

    public ObservableCollection<DownloadRow> Rows { get; } = [];

    public long BeginRead()
    {
        lock (_reads)
        {
            long started = Interlocked.Increment(ref _clock);
            Volatile.Write(ref _read, started);
            return started;
        }
    }

    public bool IsCurrent(long started) => started == Volatile.Read(ref _read);

    public void Reconcile(long started, DownloadListBody listed)
    {
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (DownloadBody item in listed.Downloads.Reverse().Where(item => Accepts(item)))
        {
            present.Add(item.Id);
            if (_changes.GetValueOrDefault(item.Id) <= started)
            {
                Show(item, snapshot: true);
            }
        }

        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            string id = Rows[i].Id;
            if (!present.Contains(id) && _changes.GetValueOrDefault(id) <= started)
            {
                _finished.Add(id);
                Rows.RemoveAt(i);
            }
        }

        foreach (string id in _changes.Where(pair => pair.Value <= started).Select(static pair => pair.Key).ToList())
        {
            _changes.Remove(id);
        }

        changed();
    }

    public bool Accepts(DownloadBody download) => string.Equals(download.Kind, kind, StringComparison.Ordinal);

    public void Follow(DownloadBody download)
    {
        if (!Accepts(download) || _finished.Contains(download.Id))
        {
            return;
        }

        _changes[download.Id] = Interlocked.Increment(ref _clock);
        int count = Rows.Count;
        Show(download, snapshot: false);
        if (Rows.Count != count || download.Stage is DownloadStages.Ready)
        {
            changed();
        }
    }

    public Task PauseOrResumeAsync(DownloadRow row, CancellationToken cancellationToken)
    {
        if (!row.CanPause && !row.CanResume)
        {
            return Task.CompletedTask;
        }

        string method = row.CanResume ? LocalMethods.DownloadResume : LocalMethods.DownloadCancel;
        DownloadBody before = row.Body;
        return RunAsync(row, async () =>
        {
            DownloadBody now = await calls.CallAsync<DownloadRefBody, DownloadBody>(method, new DownloadRefBody(row.Id), cancellationToken).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (ReferenceEquals(before, row.Body) || now.Stage is DownloadStages.Ready)
                {
                    Follow(now);
                }
            });
        });
    }

    public Task CancelAsync(DownloadRow row, CancellationToken cancellationToken) => RunAsync(row, async () =>
    {
        if (row.IsRunning)
        {
            DownloadBody stopped = await calls.CallAsync<DownloadRefBody, DownloadBody>(LocalMethods.DownloadCancel, new DownloadRefBody(row.Id), cancellationToken).ConfigureAwait(false);
            ui.Post(() => Follow(stopped));
            if (string.Equals(stopped.Stage, DownloadStages.Ready, StringComparison.Ordinal))
            {
                return;
            }
        }

        _ = await calls.CallAsync<DownloadRefBody, DownloadListBody>(LocalMethods.DownloadDiscard, new DownloadRefBody(row.Id), cancellationToken).ConfigureAwait(false);
        ui.Post(() =>
        {
            _finished.Add(row.Id);
            _changes[row.Id] = Interlocked.Increment(ref _clock);
            _ = Rows.Remove(row);
            changed();
        });
    });

    private void Show(DownloadBody item, bool snapshot)
    {
        DownloadRow? row = Rows.FirstOrDefault(shown => string.Equals(shown.Id, item.Id, StringComparison.Ordinal));
        if (string.Equals(item.Stage, DownloadStages.Ready, StringComparison.Ordinal))
        {
            if (row is not null)
            {
                Rows.Remove(row);
            }

            if (_finished.Add(item.Id) && (!snapshot || row is not null))
            {
                ready(item);
            }
        }
        else if (!_finished.Contains(item.Id))
        {
            if (row is null)
            {
                Rows.Insert(0, new DownloadRow(item));
            }
            else
            {
                row.Body = item;
            }
        }
    }

    private async Task RunAsync(DownloadRow row, Func<Task> run)
    {
        if (!calls.IsOwner || row.IsBusy || !Rows.Contains(row))
        {
            return;
        }

        row.IsBusy = true;
        try
        {
            await run().ConfigureAwait(false);
        }
        catch (HostCallException failure)
        {
            ui.Post(() => note(SettingsPageModel.Plain(failure)));
        }
        finally
        {
            ui.Post(() => row.IsBusy = false);
        }
    }
}
