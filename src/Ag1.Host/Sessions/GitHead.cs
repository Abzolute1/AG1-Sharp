using System.Text;

namespace Ag1.Host.Sessions;

/// <summary>
/// Whether a folder is in a Git repository, and its current branch, read from the repository's own files without running Git
/// (2026-12-03): the nearest <c>.git</c> at or above the folder, a directory or, for a worktree or a submodule, a file that names the
/// directory (<c>gitdir: …</c>); then its <c>HEAD</c>, which names the branch as <c>ref: refs/heads/&lt;branch&gt;</c>, or holds a commit
/// when no branch is checked out. Only these two small files are read, each at most <see cref="MaxBytes"/>; anything unreadable is
/// taken as no repository, never as an error.
/// </summary>
internal static class GitHead
{
    /// <summary>The most bytes read of <c>.git</c> as a file and of <c>HEAD</c>.</summary>
    public const int MaxBytes = 4 * 1024;

    /// <summary>The most folders looked at from the folder upwards.</summary>
    public const int MaxDepth = 64;

    private const string BranchPrefix = "ref: refs/heads/";

    /// <summary>What the folder is: whether it is in a repository, and its branch (null when none is checked out, or not a repository).</summary>
    public static (bool Repository, string? Branch) Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            if (GitDirectory(Path.GetFullPath(folder)) is not { } gitDirectory || Small(Path.Combine(gitDirectory, "HEAD")) is not { } head)
            {
                return (false, null);
            }

            string line = head.Split('\n')[0].Trim();
            return line.StartsWith(BranchPrefix, StringComparison.Ordinal) && line.Length > BranchPrefix.Length && !line.Any(char.IsControl)
                ? (true, line[BranchPrefix.Length..])
                : (true, null);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (false, null);
        }
    }

    /// <summary>The repository directory the folder is in, or null.</summary>
    private static string? GitDirectory(string folder)
    {
        DirectoryInfo? at = new(folder);
        for (int depth = 0; at is not null && depth < MaxDepth; depth++, at = at.Parent)
        {
            string dotGit = Path.Combine(at.FullName, ".git");
            if (Directory.Exists(dotGit))
            {
                return dotGit;
            }

            if (File.Exists(dotGit))
            {
                string? named = Small(dotGit)?.Split('\n')[0].Trim();
                const string Prefix = "gitdir:";
                return named is not null && named.StartsWith(Prefix, StringComparison.Ordinal)
                    ? Path.GetFullPath(named[Prefix.Length..].Trim(), at.FullName)
                    : null;
            }
        }

        return null;
    }

    /// <summary>A small file's text, or null when it is missing or larger than <see cref="MaxBytes"/>.</summary>
    private static string? Small(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > MaxBytes)
        {
            return null;
        }

        return Encoding.UTF8.GetString(File.ReadAllBytes(path)).Replace("\r", string.Empty, StringComparison.Ordinal);
    }
}
