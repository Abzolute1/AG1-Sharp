using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Each GitHub access change replaces the whole table. Serialize refreshes and edits together
/// and invalidate outstanding work when the account changes.
/// </summary>
internal sealed class GitHubAccessQueue(ISettingsCalls calls, IUiDispatcher ui, Action<GitHubAccessBody> show, Action<string> note)
{
    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;
    private GitHubAccessBody? _current;
    private int _account;

    public void Reset()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _account);
            _current = null;
        }
    }

    public Task RefreshAsync(CancellationToken cancellationToken) => EnqueueAsync(null, cancellationToken);

    public Task<bool> ChangeAsync(Func<GitHubAccessBody, GitHubAccessBody> change, CancellationToken cancellationToken) =>
        EnqueueAsync(change, cancellationToken);

    private async Task<bool> EnqueueAsync(Func<GitHubAccessBody, GitHubAccessBody>? change, CancellationToken cancellationToken)
    {
        if (!calls.IsOwner)
        {
            return false;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int account;
        Task before;
        lock (_gate)
        {
            account = _account;
            before = _tail;
            _tail = done.Task;
        }

        try
        {
            await before.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            GitHubAccessBody? table;
            lock (_gate)
            {
                if (_account != account || (change is not null && _current is null))
                {
                    return false;
                }

                table = _current;
            }

            GitHubAccessBody answer = change is null
                ? await calls.CallAsync<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, new EmptyBody(), cancellationToken).ConfigureAwait(false)
                : await calls.CallAsync<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, change(table!), cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                if (_account != account)
                {
                    return false;
                }

                _current = answer;
            }

            ui.Post(() =>
            {
                if (account == Volatile.Read(ref _account))
                {
                    show(answer);
                    if (change is not null)
                    {
                        note("Saved. It applies to the next GitHub request of every chat.");
                    }
                }
            });
            return true;
        }
        catch (Exception failure) when (failure is HostCallException or IOException or ObjectDisposedException)
        {
            Report(failure, account);
            return false;
        }
        finally
        {
            done.TrySetResult();
        }
    }

    private void Report(Exception failure, int account)
    {
        ui.Post(() =>
        {
            if (account == Volatile.Read(ref _account))
            {
                note(failure is HostCallException refused
                    ? SettingsPageModel.Plain(refused)
                    : "Could not confirm GitHub permissions. Check the connection before retrying.");
            }
        });
    }
}
