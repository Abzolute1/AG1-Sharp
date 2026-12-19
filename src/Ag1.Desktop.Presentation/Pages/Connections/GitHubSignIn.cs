using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// A poll belongs to one device flow. A cancellation, a disconnect or a new start supersedes
/// earlier replies, even if the Host had already sent one when the button was pressed.
/// </summary>
internal sealed class GitHubSignIn(ISettingsCalls calls, IUiDispatcher ui, Action<GitHubConnectBody, bool> follow, Action<string> refused)
{
    private int _version;
    private int _starting;
    private string? _cancelled;

    public void Reset() => Interlocked.Increment(ref _version);

    public async Task<GitHubConnectBody?> StartAsync(string way, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _starting, 1) != 0)
        {
            return null;
        }

        Volatile.Write(ref _cancelled, null);
        int version = Interlocked.Increment(ref _version);
        try
        {
            GitHubConnectBody started = await calls.CallAsync<GitHubConnectStartBody, GitHubConnectBody>(
                GitHubMethods.ConnectStart, new GitHubConnectStartBody(way), cancellationToken).ConfigureAwait(false);
            return Apply(version, started, first: true);
        }
        catch (HostCallException error)
        {
            Refused(version, error);
            return null;
        }
        finally
        {
            Volatile.Write(ref _starting, 0);
        }
    }

    public async Task<GitHubConnectBody?> StepAsync(GitHubConnectBody? flow, bool cancel, CancellationToken cancellationToken)
    {
        if (flow is null || string.Equals(flow.FlowId, Volatile.Read(ref _cancelled), StringComparison.Ordinal))
        {
            return null;
        }

        if (cancel)
        {
            Volatile.Write(ref _cancelled, flow.FlowId);
        }

        int version = Interlocked.Increment(ref _version);
        try
        {
            string method = cancel ? GitHubMethods.ConnectCancel : GitHubMethods.ConnectPoll;
            GitHubConnectBody next = await calls.CallAsync<GitHubFlowBody, GitHubConnectBody>(method, new GitHubFlowBody(flow.FlowId), cancellationToken).ConfigureAwait(false);
            return Apply(version, cancel ? next with { State = "cancelled" } : next, first: false);
        }
        catch (HostCallException error)
        {
            Refused(version, error);
            return null;
        }
    }

    private GitHubConnectBody? Apply(int version, GitHubConnectBody flow, bool first)
    {
        if (version != Volatile.Read(ref _version))
        {
            return null;
        }

        ui.Post(() =>
        {
            if (version == Volatile.Read(ref _version))
            {
                follow(flow, first);
            }
        });
        return flow;
    }

    private void Refused(int version, HostCallException error)
    {
        ui.Post(() =>
        {
            if (version == Volatile.Read(ref _version))
            {
                refused(GitHubAccountWords.Clean(SettingsPageModel.Plain(error), GitHubAccountWords.Refused));
            }
        });
    }
}
