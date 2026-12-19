using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Only the newest search may add repositories to the list or report a failure.</summary>
internal sealed class GitHubRepositoryQuery(ISettingsCalls calls, IUiDispatcher ui, ObservableCollection<GitHubRepoBody> repositories, Action<GitHubReposBody> show, Action<string> note)
{
    private int _asked;

    public void Reset() => Interlocked.Increment(ref _asked);

    public async Task ReadAsync(string query, int page, CancellationToken cancellationToken, bool refresh = false)
    {
        int asked = Interlocked.Increment(ref _asked);
        try
        {
            GitHubReposBody read = await calls.CallAsync<GitHubReposListBody, GitHubReposBody>(GitHubMethods.ReposList, new GitHubReposListBody(query.Length > 0 ? query : null, page, Refresh: refresh ? true : null), cancellationToken).ConfigureAwait(false);
            ui.Post(() =>
            {
                if (asked != Volatile.Read(ref _asked))
                {
                    return;
                }

                if (read.Page <= 1)
                {
                    repositories.Clear();
                }

                foreach (GitHubRepoBody repository in read.Repositories)
                {
                    repositories.Add(repository);
                }

                show(read);
            });
        }
        catch (HostCallException refused)
        {
            ui.Post(() =>
            {
                if (asked == Volatile.Read(ref _asked))
                {
                    note(SettingsPageModel.Plain(refused));
                }
            });
        }
    }
}
