namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the composer's folder chooser asks of the Host (plan revision 150), each through the call that already does it: the folders
/// <c>workspace.list</c> gives, a grant through the Workspaces page's own (<see cref="Pages.FoldersViewModel.GrantedAsync"/>), and a
/// blank session in a folder through New session's own (<see cref="ShellViewModel.NewSessionAsync"/>). The window's connection is one
/// (<see cref="ShellFolderCalls"/>); the tests' scripted Host is another.
/// </summary>
public interface IFolderCalls
{
    /// <summary>The granted folders, each its workspace's id and its folder.</summary>
    /// <exception cref="Contracts.Ipc.HostCallException">The Host refused, or the connection ended.</exception>
    Task<IReadOnlyList<(string WorkspaceId, string RootPath)>> GrantedAsync(CancellationToken cancellationToken);

    /// <summary>Asks the Host to grant <paramref name="path"/>: its workspace's id once the owner approved, else none and why.</summary>
    Task<(string? WorkspaceId, string Problem)> GrantAsync(string path, CancellationToken cancellationToken);

    /// <summary>Opens a session with no message yet in <paramref name="workspaceId"/>'s folder, or a chat when it is null.</summary>
    Task OpenAsync(string? workspaceId, CancellationToken cancellationToken);
}
