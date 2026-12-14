using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The folder chooser's calls on the window's connection (plan revision 150): the list and the grant of the Workspaces page, on the
/// requests and page model of <paramref name="settings"/> (the connection's now, or null while there is none), so a grant asks the owner
/// in the approval window exactly as "Grant a folder…" does; and <paramref name="open"/>, New session's own call in a folder.
/// </summary>
public sealed class ShellFolderCalls(Func<SettingsHost?> settings, Func<string?, CancellationToken, Task> open) : IFolderCalls
{
    private const string Unconnected = "The background service is not connected yet; try again in a moment.";

    /// <inheritdoc />
    public async Task<IReadOnlyList<(string WorkspaceId, string RootPath)>> GrantedAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings() is not { } host)
        {
            return [];
        }

        WorkspaceListBody listed = await host.Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        return [.. listed.Workspaces.Select(static workspace => (TypedId.Format(workspace.WorkspaceId), workspace.RootPath))];
    }

    /// <inheritdoc />
    public Task<(string? WorkspaceId, string Problem)> GrantAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings() is { } host
            ? host.Page(static (calls, ui) => new FoldersViewModel(calls, ui)).GrantedAsync(path, cancellationToken)
            : Task.FromResult<(string?, string)>((null, Unconnected));
    }

    /// <inheritdoc />
    public Task OpenAsync(string? workspaceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open(workspaceId, cancellationToken);
    }
}
