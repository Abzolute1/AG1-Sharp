namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One folder the composer's folder chooser offers (plan revision 150): a granted workspace, or the chats' own folder, with when a
/// session of it was last active.
/// </summary>
/// <param name="WorkspaceId">Its workspace's id as the Host formats it; null for the chats' folder, which New session's own call opens.</param>
/// <param name="RootPath">The folder.</param>
/// <param name="Name">The name the chooser shows: the folder's own, or "Chats".</param>
/// <param name="LastUsed">When a session of it was last active; null when none was.</param>
public sealed record WorkspaceChoice(string? WorkspaceId, string RootPath, string Name, DateTimeOffset? LastUsed)
{
    /// <summary>Whether it is the chats' folder, where a chat with no project folder works.</summary>
    public bool IsChat => WorkspaceId is null;

    /// <summary>The automation id of its row in the chooser.</summary>
    public string AutomationId => "composer.folder.choice." + (WorkspaceId ?? "chats");

    /// <summary>What a screen reader says of its row.</summary>
    public string AccessibleName => IsChat ? "Chats, no project folder, " + RootPath : Name + ", " + RootPath;

    /// <summary>Whether <paramref name="path"/> names this folder, without regard to case or a trailing separator.</summary>
    public bool Is(string path) => FolderPaths.Same(RootPath, path);
}
