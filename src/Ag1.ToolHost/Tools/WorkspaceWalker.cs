using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Revision;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// Walks a directory tree of the workspace for <c>grep</c> and <c>find</c> (design spec §7.7 PA-8). Files come
/// in a fixed order: each directory's entries by name, a directory's content before the entry after it. Links
/// are never entered, <c>.git</c> directories are never searched, and the walk goes at most 32 levels deep. With
/// ignore rules (audit T6), what they leave out is neither listed nor entered, and the walk counts it; of a folder
/// with more than 10,000 entries the first 10,000 are walked and the walk notes it (audit T15).
/// </summary>
internal static class WorkspaceWalker
{
    private const string GitDirectory = ".git";

    /// <summary>The files below <paramref name="basePath"/>; null starts at the workspace root. Null <paramref name="ignore"/> walks everything.</summary>
    public static IEnumerable<WalkedFile> Files(WorkspaceHandle workspace, string? basePath, WalkState state, SearchIgnore? ignore, CancellationToken cancellationToken)
    {
        string? start = Normalize(basePath);
        IReadOnlyList<GitIgnore> above = ignore is null ? [] : SearchIgnore.Above(workspace, start, state);
        return Walk(new Walker(workspace, start, state, ignore, cancellationToken), string.Empty, 1, above);
    }

    /// <summary>A model path with <c>/</c> between its components.</summary>
    public static string? Normalize(string? path) => path?.Replace('\\', '/');

    /// <summary>The directory entry a path names, or null when nothing has that name.</summary>
    public static WorkspaceEntry? Find(WorkspaceHandle workspace, string path)
    {
        IReadOnlyList<string> components = WorkspacePath.Parse(path).Components;
        string? parent = components.Count == 1 ? null : string.Join('/', components.Take(components.Count - 1));
        try
        {
            return workspace.List(parent, out _).FirstOrDefault(entry => string.Equals(entry.Name, components[^1], StringComparison.OrdinalIgnoreCase));
        }
        catch (WorkspacePathException missing) when (missing.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }
    }

    private static IEnumerable<WalkedFile> Walk(Walker walker, string relative, int depth, IReadOnlyList<GitIgnore> gitIgnores)
    {
        walker.CancellationToken.ThrowIfCancellationRequested();
        string? directory = Join(walker.BasePath, relative);
        IReadOnlyList<WorkspaceEntry>? entries = List(walker, directory, isRoot: relative.Length == 0);
        if (entries is null)
        {
            yield break;
        }

        if (walker.Ignore is not null
            && entries.FirstOrDefault(static entry => string.Equals(entry.Name, GitIgnore.FileName, StringComparison.OrdinalIgnoreCase)) is { IsDirectory: false, IsReparsePoint: false } own
            && SearchIgnore.Read(walker.Workspace, directory ?? string.Empty, own, walker.State) is { } file)
        {
            gitIgnores = [file, .. gitIgnores];
        }

        // The built-in names are ignored by position, as the source revision ignores them (audit G1): bin beside a project file, not everywhere.
        IReadOnlySet<string> defaults = IgnoreRules.DefaultsAt(root: string.IsNullOrEmpty(directory), entries);
        foreach (WorkspaceEntry entry in entries)
        {
            string path = relative.Length == 0 ? entry.Name : relative + "/" + entry.Name;
            string full = Join(walker.BasePath, path)!;
            if (entry.IsReparsePoint || (entry.IsDirectory && string.Equals(entry.Name, GitDirectory, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (walker.Ignore?.Ignores(full, entry.Name, entry.IsDirectory, defaults, gitIgnores) == true)
            {
                walker.State.Ignore(entry.IsDirectory ? full + "/" : full);
                continue;
            }

            if (!entry.IsDirectory)
            {
                yield return new WalkedFile(path, full, entry);
            }
            else if (depth >= WorkspaceHandle.MaxRecursionDepth)
            {
                walker.State.TooDeep();
            }
            else
            {
                foreach (WalkedFile below in Walk(walker, path, depth + 1, gitIgnores))
                {
                    yield return below;
                }
            }
        }
    }

    /// <summary>
    /// Lists one directory of the walk. The directory the walk starts in must be listable; one further down that
    /// cannot be listed is left out and noted. Of a directory larger than a listing may be, the first entries are walked.
    /// </summary>
    private static IReadOnlyList<WorkspaceEntry>? List(Walker walker, string? path, bool isRoot)
    {
        try
        {
            IReadOnlyList<WorkspaceEntry> entries = walker.Workspace.List(path, out bool truncated);
            if (truncated)
            {
                walker.State.Cut(path ?? string.Empty);
            }

            return entries;
        }
        catch (WorkspacePathException) when (!isRoot)
        {
            walker.State.Unlisted();
            return null;
        }
    }

    private static string? Join(string? basePath, string relative) =>
        relative.Length == 0 ? basePath : basePath is null ? relative : basePath + "/" + relative;

    /// <summary>What every level of one walk shares.</summary>
    private sealed record Walker(WorkspaceHandle Workspace, string? BasePath, WalkState State, SearchIgnore? Ignore, CancellationToken CancellationToken);
}
