namespace Ag1.Gate.Steps;

/// <summary>
/// The workspace folder a gate step grants through the published Host keeps its identity from run to run (2026-12-03). The Host names
/// a workspace's AppContainers by the granted folder's identity, and Windows keeps an entry for every container that ever ran until
/// the user signs out; a folder made anew each run is a new identity, so new containers. A step therefore empties its folder and the
/// workspace's contents, and keeps the workspace folder itself: each worktree's gate runs in the same few containers every time.
/// </summary>
internal static class StableWorkspace
{
    /// <summary>Deletes everything in <paramref name="directory"/> but <paramref name="workspace"/>, and everything in that; both exist afterwards.</summary>
    public static void Clear(string directory, string workspace)
    {
        Directory.CreateDirectory(workspace);
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory).Where(entry => !string.Equals(Path.GetFullPath(entry), Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase)))
        {
            Delete(entry);
        }

        foreach (string entry in Directory.EnumerateFileSystemEntries(workspace))
        {
            Delete(entry);
        }
    }

    private static void Delete(string entry)
    {
        if (Directory.Exists(entry))
        {
            Directory.Delete(entry, recursive: true);
            return;
        }

        File.SetAttributes(entry, FileAttributes.Normal);
        File.Delete(entry);
    }
}
