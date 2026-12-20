using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Views;

namespace Ag1.Desktop;

/// <summary>
/// Starting a new session with no ceremony (the owner's "open a chat and write to a model", 2026-12-03): New session goes to the start
/// (2026-12-12), whose first send makes a chat with no folder, with the default model; with no start, straight to an empty composer.
/// The Host keeps a chat in its own folder, <c>%USERPROFILE%\AG1 Sharp</c>, granted the first time it is needed; the sidebar lists such chats under "Chats". A session in a project folder starts from that
/// folder's sessions ("New session in this folder") or from Workspaces; or, when the owner chose a folder for new sessions in Settings →
/// General and it is still granted, in that folder.
/// </summary>
internal static class NewSessions
{
    /// <summary>Resolve the saved folder first so the start and the eventual session agree on the destination.</summary>
    public static async Task StartAsync(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Shell.State != ConnectionState.Connected)
        {
            return;
        }

        string? chosen = await ChosenFolderAsync(context.Shell, context.Preferences).ConfigureAwait(true);
        if (context.Shell.State != ConnectionState.Connected || context.Start?.Open(chosen) == true)
        {
            return;
        }

        await context.Shell.NewSessionAsync(workspaceId: chosen, CancellationToken.None).ConfigureAwait(true);
        context.Nav.Show(string.Empty);
        context.Commands.FocusComposer();
    }

    /// <summary>A folder's "New session in this folder": the start carrying that folder, or a session in it at once.</summary>
    public static async Task StartInAsync(ShellContext context, string workspaceId)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Start?.Open(workspaceId) == true)
        {
            return;
        }

        await context.Shell.NewSessionAsync(workspaceId, CancellationToken.None).ConfigureAwait(true);
        context.Nav.Show(string.Empty);
        context.Commands.FocusComposer();
    }

    /// <summary>The folder chosen for new sessions in Settings → General while it is still granted; null for a chat with no folder.</summary>
    public static async Task<string?> ChosenFolderAsync(ShellViewModel shell, DisplayPreferences preferences)
    {
        string folder = preferences.NewSessionFolder;
        if (folder.Length > 0 && shell.WorkspacesPage is { Workspaces.Count: 0 } granted)
        {
            await granted.LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }

        return folder.Length > 0 && shell.WorkspacesPage?.Workspaces.Any(row => string.Equals(row.WorkspaceId, folder, StringComparison.Ordinal)) == true ? folder : null;
    }
}
