using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Folders and tools → Workspaces: the folders the agent may work in, as <c>workspace.list</c> gives them, in one framed list; "Grant a
/// folder…" and each folder's Revoke only ask the Host, which confirms each in the approval sheet, and the list is read again after. A
/// grant of a large folder says how far it has come (<c>workspace.grant.progress</c>). Nothing here grants or revokes anything itself.
/// </summary>
public sealed partial class FoldersViewModel : SettingsPageModel
{
    public FoldersViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>What a workspace is, in plain words.</summary>
    public static string Lead =>
        "The folders the agent may work in. It reads and changes files only inside these, and AG1 Sharp asks you before it grants or revokes one.";

    /// <summary>The granted folders, as the Host lists them.</summary>
    public ObservableCollection<WorkspaceRow> Workspaces { get; } = [];

    /// <summary>Whether a grant is on its way.</summary>
    [ObservableProperty]
    public partial bool IsGranting { get; private set; }

    /// <summary>How far a grant has come, in words; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = string.Empty;

    /// <summary>Why this window changes nothing here, in plain words; empty for the owner's.</summary>
    public string ReadOnlyWords => CanChange ? string.Empty : "Only the owner's window can grant or revoke a folder. This window shows them.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        WorkspaceListBody listed = await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Show(listed));
        return listed.Workspaces.Count == 0;
    }

    /// <summary>Asks the Host to grant <paramref name="path"/>; it returns once the Host has the owner's answer.</summary>
    public async Task GrantAsync(string path, CancellationToken cancellationToken) => _ = await GrantedAsync(path, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Asks the Host to grant <paramref name="path"/>, as <see cref="GrantAsync"/>: the granted workspace's id once the Host has the owner's
    /// yes, else none and why, in the words the page shows (the composer's folder chooser grants through this, plan revision 150).
    /// </summary>
    public async Task<(string? WorkspaceId, string Problem)> GrantedAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (string.IsNullOrWhiteSpace(path))
        {
            return (null, "Choose a folder first.");
        }

        if (!CanChange || IsGranting)
        {
            return (null, CanChange ? "Another folder is being granted; try again once it is done." : ReadOnlyWords);
        }

        Ui.Post(() => (IsGranting, Progress) = (true, string.Empty));
        string name = WorkspaceRow.NameOf(path);
        string? id = null;
        string problem = string.Empty;
        try
        {
            _ = await SaveAsync(
                async () =>
                {
                    try
                    {
                        WorkspaceInfoBody granted = await Calls.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(path), cancellationToken).ConfigureAwait(false);
                        id = TypedId.Format(granted.WorkspaceId);
                    }
                    catch (HostCallException refused)
                    {
                        problem = Plain(refused);
                        throw;
                    }

                    WorkspaceListBody listed = await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
                    Ui.Post(() =>
                    {
                        Show(listed);
                        State = listed.Workspaces.Count == 0 ? SettingsPageState.Empty : SettingsPageState.Ready;
                    });
                },
                name + " was granted. New sessions can work in it.").ConfigureAwait(false);
        }
        finally
        {
            Ui.Post(() => (IsGranting, Progress) = (false, string.Empty));
        }

        return (id, id is null && problem.Length == 0 ? "The folder was not granted." : problem);
    }

    /// <summary>Asks the Host to revoke <paramref name="row"/>'s folder; it returns once the Host has the owner's answer.</summary>
    public async Task RevokeAsync(WorkspaceRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || IsGranting)
        {
            return;
        }

        _ = await SaveAsync(
            async () =>
            {
                _ = await Calls.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(WorkspaceId.Parse(row.WorkspaceId)), cancellationToken).ConfigureAwait(false);
                WorkspaceListBody listed = await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
                Ui.Post(() =>
                {
                    Show(listed);
                    State = listed.Workspaces.Count == 0 ? SettingsPageState.Empty : SettingsPageState.Ready;
                });
            },
            row.Name + " was revoked. The agent can no longer reach it.").ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, UiMethods.WorkspaceGrantProgress, StringComparison.Ordinal))
        {
            WorkspaceGrantProgressBody progress = IpcBody.Decode<WorkspaceGrantProgressBody>(envelope.Body);
            Ui.Post(() => Progress = IsGranting ? Words(progress) : string.Empty);
        }
        else if (!IsGranting && State is SettingsPageState.Ready or SettingsPageState.Empty && HostReads.WorkspaceEvent(envelope))
        {
            // Another window granted or revoked a folder.
            _ = LoadAsync(CancellationToken.None);
        }
    }

    /// <summary>How far a grant has come, in words.</summary>
    public static string Words(WorkspaceGrantProgressBody progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return progress.Stage switch
        {
            "surveying" => "Looking through the folder…",
            "propagating" when progress.Total > 0 => "Giving access: " + progress.Done.ToString("N0", CultureInfo.InvariantCulture) + " of " + progress.Total.ToString("N0", CultureInfo.InvariantCulture) + " files and folders",
            "propagating" => "Giving access…",
            "verifying" => "Checking the access…",
            _ => string.Empty,
        };
    }

    private void Show(WorkspaceListBody listed)
    {
        Workspaces.Clear();
        foreach (WorkspaceInfoBody workspace in listed.Workspaces)
        {
            Workspaces.Add(new WorkspaceRow(TypedId.Format(workspace.WorkspaceId), workspace.RootPath, CanChange));
        }
    }
}
