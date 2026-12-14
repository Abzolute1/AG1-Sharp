namespace Ag1.Desktop.Presentation.Shell;

/// <summary>A granted workspace, as <c>workspace.list</c> gives it (C16).</summary>
/// <param name="WorkspaceId">Its id, as the Host formats it.</param>
/// <param name="RootPath">The directory granted.</param>
public sealed record WorkspaceItem(string WorkspaceId, string RootPath)
{
    /// <summary>The directory's own name, which the views show: <c>C:\work\app</c> is <c>app</c>.</summary>
    public string Name => Path.GetFileName(RootPath.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : RootPath;

    /// <summary>The automation id of its entry in the new-session menu.</summary>
    public string MenuId => "sidebar.new-session." + WorkspaceId;
}
