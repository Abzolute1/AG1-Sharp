using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Revision;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// What <c>grep</c> and <c>find</c> leave out unless a call sets <c>includeIgnored</c> (audit T6): what a source revision
/// leaves out (<see cref="IgnoreRules"/>: the built-in folder names and <c>.ag1s/ignore</c>), and what the workspace's
/// <c>.gitignore</c> files leave out, as <see cref="GitIgnore"/> reads them.
/// </summary>
internal sealed class SearchIgnore
{
    /// <summary>The largest <c>.gitignore</c> that is read; a larger one is not used, and the result says so.</summary>
    public const int MaxGitIgnoreBytes = 1024 * 1024;

    private readonly IgnoreRules _rules;

    private SearchIgnore(IgnoreRules rules) => _rules = rules;

    /// <summary>The workspace's rules. When <c>.ag1s/ignore</c> cannot be used, the rest still apply and the walk notes it.</summary>
    public static async Task<SearchIgnore> ReadAsync(WorkspaceHandle workspace, WalkState state, CancellationToken cancellationToken)
    {
        try
        {
            return new SearchIgnore(await IgnoreRules.ReadAsync(workspace, cancellationToken).ConfigureAwait(false));
        }
        catch (ToolException invalid) when (invalid.Code == ErrorCodes.IgnoreFileInvalid)
        {
            state.Note($"{IgnoreRules.FilePath} is not valid and was not applied (only .gitignore and the built-in folder names were)");
            return new SearchIgnore(IgnoreRules.None);
        }
    }

    /// <summary>
    /// The <c>.gitignore</c> files of the folders above <paramref name="directory"/> (a workspace path, null for the root),
    /// deepest first: they apply to a walk that starts there. The folder's own file is read when the walk lists it.
    /// </summary>
    public static IReadOnlyList<GitIgnore> Above(WorkspaceHandle workspace, string? directory, WalkState state)
    {
        if (directory is null)
        {
            return [];
        }

        IReadOnlyList<string> components = WorkspacePath.Parse(directory).Components;
        var files = new List<GitIgnore>();
        for (int count = 0; count < components.Count; count++)
        {
            string folder = string.Join('/', components.Take(count));
            if (WorkspaceWalker.Find(workspace, folder.Length == 0 ? GitIgnore.FileName : folder + "/" + GitIgnore.FileName) is { IsDirectory: false, IsReparsePoint: false } entry
                && Read(workspace, folder, entry, state) is { } file)
            {
                files.Insert(0, file);
            }
        }

        return files;
    }

    /// <summary>The <c>.gitignore</c> in <paramref name="folder"/> (empty for the root), whose entry is <paramref name="entry"/>; null when it cannot be used.</summary>
    public static GitIgnore? Read(WorkspaceHandle workspace, string folder, WorkspaceEntry entry, WalkState state)
    {
        string path = folder.Length == 0 ? GitIgnore.FileName : folder + "/" + GitIgnore.FileName;
        if (entry.Length > MaxGitIgnoreBytes)
        {
            state.Note($"{path} is larger than {MaxGitIgnoreBytes} bytes and was not applied");
            return null;
        }

        try
        {
            return GitIgnore.Parse(folder, TextFile.DecodeForDisplay(workspace.ReadAllBytes(path)));
        }
        catch (WorkspacePathException unread)
        {
            state.Note($"{path} could not be read ({unread.Code}) and was not applied");
            return null;
        }
    }

    /// <summary>Whether the entry at <paramref name="path"/>, named <paramref name="name"/>, is left out under <paramref name="gitIgnores"/> (deepest first).</summary>
    public bool Ignores(string path, string name, bool isDirectory, IReadOnlySet<string> defaults, IReadOnlyList<GitIgnore> gitIgnores) =>
        (isDirectory ? _rules.IgnoresDirectory(path, name, defaults) : _rules.IgnoresFile(path, name)) || GitIgnore.Ignores(gitIgnores, path, isDirectory);
}
