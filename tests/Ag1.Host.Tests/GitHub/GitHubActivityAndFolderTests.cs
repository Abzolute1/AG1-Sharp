using Ag1.Contracts.Ipc;
using Ag1.Domain.GitHub;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The record of what models did on GitHub, bounded and emptied only by the owner, and the repositories a chat's folder belongs to, read
/// from its git config without running git (2026-12-03).
/// </summary>
public sealed class GitHubActivityAndFolderTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static GitHubActivityEntryBody Entry(int number, string repository = "octo/hello", string model = "Qwen") =>
        new($"2026-12-03T10:{number / 60 % 60:00}:{number % 60:00}Z", repository, "Read #" + number, "Done", Write: false, model, "ses_1", 200, null);

    [Fact]
    public void The_record_keeps_the_newest_entries_up_to_its_bound_and_lists_them_newest_first()
    {
        var activity = new GitHubActivity(_folder.Path);
        int total = GitHubActivity.Kept + (GitHubActivity.Kept / 4) + 1;

        for (int number = 0; number < total; number++)
        {
            activity.Add(Entry(number));
        }

        GitHubActivityBody listed = activity.List(new GitHubActivityListBody(Limit: 500));
        Assert.Equal((GitHubActivity.Kept, GitHubActivity.Kept, 500), (listed.Total, listed.Kept, listed.Entries.Count));
        Assert.Equal("Read #" + (total - 1), listed.Entries[0].What);
        Assert.Equal(GitHubActivity.Kept, File.ReadAllLines(Path.Combine(_folder.Path, "github-activity.jsonl")).Length);
        Assert.Equal(50, activity.List(new GitHubActivityListBody()).Entries.Count);
        Assert.Single(activity.List(new GitHubActivityListBody(Limit: 0)).Entries);
        Assert.Equal(500, activity.List(new GitHubActivityListBody(Limit: 100_000)).Entries.Count);
    }

    [Fact]
    public void The_record_reads_per_repository_and_per_model_cuts_long_words_and_drops_a_line_cut_by_a_crash()
    {
        var activity = new GitHubActivity(_folder.Path);
        activity.Add(Entry(1, "octo/hello", "Qwen"));
        activity.Add(Entry(2, "acme/site", "Opus") with { What = new string('w', 1000), Link = "https://github.com/acme/site/pull/2" });
        File.AppendAllText(Path.Combine(_folder.Path, "github-activity.jsonl"), "{\"at\":\"2026-12");
        activity.Add(Entry(3, "Octo/Hello", "Qwen"));

        Assert.Equal(["Read #3", "Read #1"], activity.List(new GitHubActivityListBody(Repository: "octo/hello")).Entries.Select(static entry => entry.What), StringComparer.Ordinal);
        GitHubActivityEntryBody opus = Assert.Single(activity.List(new GitHubActivityListBody(Model: "opus")).Entries);
        Assert.Equal((300, "https://github.com/acme/site/pull/2"), (opus.What.Length, opus.Link));
        Assert.Equal(3, activity.List(new GitHubActivityListBody()).Total);
    }

    [Fact]
    public void Only_the_owner_empties_the_record_and_the_page_is_told()
    {
        var changes = new List<string>();
        var activity = new GitHubActivity(_folder.Path) { Changed = changes.Add };
        activity.Add(Entry(1));

        activity.Clear();

        Assert.Empty(activity.List(new GitHubActivityListBody()).Entries);
        Assert.Equal([GitHubChanges.Activity], changes, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("https://github.com/octo/hello.git", "octo/hello")]
    [InlineData("https://github.com/octo/hello", "octo/hello")]
    [InlineData("git@github.com:octo/hello.git", "octo/hello")]
    [InlineData("ssh://git@github.com/octo/hello.git", "octo/hello")]
    [InlineData("https://gitlab.com/octo/hello.git", null)]
    [InlineData("https://github.com/octo", null)]
    [InlineData("C:/repos/hello", null)]
    public void A_remotes_address_names_its_repository_on_github(string address, string? repository) =>
        Assert.Equal(repository, GitHubFolders.RepositoryOf(address));

    [Fact]
    public void A_folders_repositories_are_its_remotes_on_github_origin_first_from_a_subfolder_too()
    {
        string repository = Path.Combine(_folder.Path, "app");
        Directory.CreateDirectory(Path.Combine(repository, ".git"));
        Directory.CreateDirectory(Path.Combine(repository, "src", "deep"));
        File.WriteAllText(Path.Combine(repository, ".git", "config"), """
            [core]
            	bare = false
            [remote "upstream"]
            	url = https://github.com/octo/hello.git
            [remote "origin"]
            	url = git@github.com:me/hello.git
            	fetch = +refs/heads/*:refs/remotes/origin/*
            [remote "mirror"]
            	url = https://gitlab.com/me/hello.git
            """);

        GitHubFolder folder = GitHubFolders.Of(Path.Combine(repository, "src", "deep"));

        Assert.Equal("me/hello", folder.Own);
        Assert.Equal(["octo/hello"], folder.Others, StringComparer.Ordinal);
    }

    [Fact]
    public void A_worktrees_repositories_are_read_from_the_shared_config()
    {
        string main = Path.Combine(_folder.Path, "main");
        string gitDirectory = Path.Combine(main, ".git", "worktrees", "feature");
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(main, ".git", "config"), "[remote \"origin\"]\n\turl = https://github.com/me/app\n");
        File.WriteAllText(Path.Combine(gitDirectory, "commondir"), "../..\n");
        string worktree = Path.Combine(_folder.Path, "feature");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + gitDirectory + "\n");

        Assert.Equal("me/app", GitHubFolders.Of(worktree).Own);
    }

    [Fact]
    public void A_folder_that_is_no_repository_belongs_to_none()
    {
        string plain = Path.Combine(_folder.Path, "plain");
        Directory.CreateDirectory(plain);

        Assert.Equal(GitHubFolder.None, GitHubFolders.Of(plain));
        Assert.Equal(GitHubFolder.None, GitHubFolders.Of(null));
    }
}
