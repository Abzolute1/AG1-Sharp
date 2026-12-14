using Ag1.Domain.GitHub;

namespace Ag1.Host.GitHub;

/// <summary>
/// The GitHub repositories a chat's folder belongs to (2026-12-03), read from the git config of the repository the folder is in: each
/// remote whose address is on github.com, <c>origin</c> first as the folder's own. Git itself is not run; a folder that is no repository,
/// or whose config cannot be read, belongs to none.
/// </summary>
internal static class GitHubFolders
{
    private const int MaxConfigBytes = 256 * 1024;

    /// <summary>The repositories of <paramref name="folder"/>; <see cref="GitHubFolder.None"/> when it has none on GitHub.</summary>
    public static GitHubFolder Of(string? folder)
    {
        try
        {
            if (folder is null || ConfigOf(folder) is not { } config)
            {
                return GitHubFolder.None;
            }

            List<(string Remote, string Repository)> remotes = Remotes(config);
            if (remotes.Count == 0)
            {
                return GitHubFolder.None;
            }

            string own = remotes.FirstOrDefault(static remote => string.Equals(remote.Remote, "origin", StringComparison.Ordinal)).Repository ?? remotes[0].Repository;
            return new GitHubFolder(own, [.. remotes.Select(static remote => remote.Repository).Where(repository => !string.Equals(repository, own, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)]);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return GitHubFolder.None;
        }
    }

    /// <summary>The <c>owner/name</c> a remote's address names on github.com; null for another host or a form not read.</summary>
    public static string? RepositoryOf(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        string text = address.Trim();
        string? path = null;
        if (text.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
        {
            path = text["git@github.com:".Length..];
        }
        else if (Uri.TryCreate(text, UriKind.Absolute, out Uri? url) && url.Scheme is "https" or "http" or "ssh" or "git" && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            path = url.AbsolutePath.TrimStart('/');
        }

        if (path is null)
        {
            return null;
        }

        path = path.TrimEnd('/');
        path = path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
        return path.Split('/') is [{ } owner, { } name] && GitHubAccessPolicy.IsName(owner) && GitHubAccessPolicy.IsName(name) ? owner + "/" + name : null;
    }

    private static string? ConfigOf(string folder)
    {
        for (DirectoryInfo? at = new(folder); at is not null; at = at.Parent)
        {
            string dotGit = Path.Combine(at.FullName, ".git");
            if (Directory.Exists(dotGit))
            {
                return Read(Path.Combine(dotGit, "config"));
            }

            if (File.Exists(dotGit))
            {
                // A worktree or a submodule: ".git" names the git directory, whose "commondir" names the shared one with the config.
                string named = File.ReadAllText(dotGit).Trim();
                if (!named.StartsWith("gitdir:", StringComparison.Ordinal))
                {
                    return null;
                }

                string gitDirectory = Path.GetFullPath(Path.Combine(at.FullName, named["gitdir:".Length..].Trim()));
                string common = Path.Combine(gitDirectory, "commondir");
                string shared = File.Exists(common) ? Path.GetFullPath(Path.Combine(gitDirectory, File.ReadAllText(common).Trim())) : gitDirectory;
                return Read(Path.Combine(shared, "config"));
            }
        }

        return null;
    }

    private static string? Read(string file) => File.Exists(file) && new FileInfo(file).Length <= MaxConfigBytes ? File.ReadAllText(file) : null;

    private static List<(string Remote, string Repository)> Remotes(string config)
    {
        var remotes = new List<(string, string)>();
        string? remote = null;
        foreach (string raw in config.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                remote = line.StartsWith("[remote \"", StringComparison.Ordinal) && line.EndsWith("\"]", StringComparison.Ordinal) ? line[9..^2] : null;
                continue;
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (remote is not null && equals > 0 && string.Equals(line[..equals].Trim(), "url", StringComparison.OrdinalIgnoreCase) && RepositoryOf(line[(equals + 1)..]) is { } repository)
            {
                remotes.Add((remote, repository));
            }
        }

        return remotes;
    }
}
