using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The Workspaces page (P6.4 contract 3; plan revision 85, design notes C30): the granted workspaces and the
/// toolchain directories as <c>workspace.list</c> gives them. Granting and revoking only send the request: the Host asks in the
/// approval dialog and decides, and the list is read again afterwards. Nothing here grants or revokes anything itself.
/// </summary>
public sealed partial class WorkspacesViewModel : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;

    public WorkspacesViewModel(HostConnection connection, IUiDispatcher ui)
    {
        _connection = connection;
        _ui = ui;
    }

    /// <summary>The granted workspaces, as the Host lists them.</summary>
    public ObservableCollection<WorkspaceRow> Workspaces { get; } = [];

    /// <summary>The toolchain directories granted read-only to every tier.</summary>
    public ObservableCollection<string> Toolchains { get; } = [];

    /// <summary>What each tier can read, write and reach: fixed text of what is enforced (§7.8, SI-01), not policy.</summary>
    public IReadOnlyList<TierLine> Tiers { get; } = TierLine.All;

    /// <summary>What became of the last request, or why none can be sent; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>Whether a request is on its way: the dialog asks, and nothing else is sent.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Whether workspaces can be granted and revoked here: an owner connection, nothing on its way.</summary>
    public bool CanChange => _connection.IsOwner && !IsBusy;

    /// <summary>Whether no workspace is granted.</summary>
    public bool HasNone => Workspaces.Count == 0;

    /// <summary>Whether no toolchain directory is granted.</summary>
    public bool HasNoToolchains => Toolchains.Count == 0;

    /// <summary>What the page says of changing workspaces.</summary>
    public string Explanation => _connection.IsOwner
        ? "Granting or revoking a workspace changes what the model's processes can reach. The background service asks you to confirm each one."
        : "This window is not an owner, so it cannot grant or revoke a workspace; the Advanced tab of a session says why.";

    /// <summary>Reads the list from the Host.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        WorkspaceListBody listed = await _connection.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(listed));
    }

    /// <summary>Asks the Host to grant <paramref name="path"/>; it returns once the Host has the owner's answer.</summary>
    public Task GrantAsync(string path, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(path) ? Task.CompletedTask : SendAsync(
            async () =>
            {
                WorkspaceInfoBody granted = await _connection.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(path), cancellationToken).ConfigureAwait(false);
                return "Granted: " + granted.RootPath;
            },
            cancellationToken);

    /// <summary>Asks the Host to revoke <paramref name="row"/>'s workspace; it returns once the Host has the owner's answer.</summary>
    public Task RevokeAsync(WorkspaceRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return SendAsync(
            async () =>
            {
                await _connection.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(WorkspaceId.Parse(row.WorkspaceId)), cancellationToken).ConfigureAwait(false);
                return "Revoked: " + row.RootPath;
            },
            cancellationToken);
    }

    /// <summary>Shows what <c>workspace.list</c> gave.</summary>
    public void Show(WorkspaceListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Workspaces.Clear();
        foreach (WorkspaceInfoBody workspace in listed.Workspaces)
        {
            Workspaces.Add(new WorkspaceRow(TypedId.Format(workspace.WorkspaceId), workspace.RootPath, _connection.IsOwner));
        }

        Toolchains.Clear();
        foreach (string toolchain in listed.Toolchains ?? [])
        {
            Toolchains.Add(toolchain);
        }

        OnPropertyChanged(nameof(HasNone));
        OnPropertyChanged(nameof(HasNoToolchains));
    }

    private async Task SendAsync(Func<Task<string>> send, CancellationToken cancellationToken)
    {
        if (!CanChange)
        {
            return;
        }

        _ui.Post(() =>
        {
            IsBusy = true;
            Note = string.Empty;
            OnPropertyChanged(nameof(CanChange));
        });
        string note;
        try
        {
            note = await send().ConfigureAwait(false);
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            note = "Nothing changed: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The request could not be sent: " + ended.Message;
        }

        _ui.Post(() =>
        {
            IsBusy = false;
            Note = note;
            OnPropertyChanged(nameof(CanChange));
        });
    }
}
