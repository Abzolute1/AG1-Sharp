namespace Ag1.Desktop.Presentation.Pages;

/// <summary>A granted workspace on the Workspaces page (C30).</summary>
/// <param name="WorkspaceId">Its id, as the Host formats it.</param>
/// <param name="RootPath">Its folder.</param>
/// <param name="CanRevoke">Whether this connection may ask to revoke it: an owner's.</param>
public sealed record WorkspaceRow(string WorkspaceId, string RootPath, bool CanRevoke = false)
{
    /// <summary>The folder's own name.</summary>
    public string Name => NameOf(RootPath);

    /// <summary>The automation id of its Revoke button.</summary>
    public string RevokeId => "workspaces.revoke." + WorkspaceId;

    /// <summary>The name of its Revoke button.</summary>
    public string RevokeName => "Revoke the workspace " + RootPath + "; the background service will ask you to confirm";

    /// <summary>A folder's own name: the last part of <paramref name="path"/>, or the whole path for a drive.</summary>
    public static string NameOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.GetFileName(path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : path;
    }
}
