using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Testing.Journals;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// The Git branch of a session's folder (2026-12-03), read by the Host from the repository's own files without running Git: a branch
/// checked out, a folder below the repository's top, a worktree whose <c>.git</c> is a file, no branch when a commit is checked out,
/// and no repository for a plain folder or a <c>HEAD</c> too large to be one; <c>session.list</c> carries it, read again at each listing.
/// </summary>
public sealed class GitHeadTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-githead-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_branch_is_read_at_the_top_and_below_it_and_through_a_worktree_s_git_file()
    {
        string repository = Repository("project", "ref: refs/heads/feature/panel\n");
        string below = Directory.CreateDirectory(Path.Combine(repository, "src", "deep")).FullName;
        string worktree = Directory.CreateDirectory(Path.Combine(_root, "worktree")).FullName;
        string worktreeGit = Directory.CreateDirectory(Path.Combine(repository, ".git", "worktrees", "one")).FullName;
        File.WriteAllText(Path.Combine(worktreeGit, "HEAD"), "ref: refs/heads/fix\r\n");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: ../project/.git/worktrees/one\n");

        Assert.Equal((true, "feature/panel"), GitHead.Read(repository));
        Assert.Equal((true, "feature/panel"), GitHead.Read(below));
        Assert.Equal((true, "fix"), GitHead.Read(worktree));
    }

    [Fact]
    public void A_commit_checked_out_has_no_branch_and_a_plain_folder_or_an_oversized_head_is_no_repository()
    {
        string detached = Repository("detached", "4f1c2b0e9d8a7c6b5a4f3e2d1c0b9a8f7e6d5c4b\n");
        string oversized = Repository("oversized", "ref: refs/heads/" + new string('x', GitHead.MaxBytes) + "\n");
        string plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;

        Assert.Equal((true, (string?)null), GitHead.Read(detached));
        Assert.Equal((false, (string?)null), GitHead.Read(oversized));
        Assert.Equal((false, (string?)null), GitHead.Read(plain));
        Assert.Equal((false, (string?)null), GitHead.Read(Path.Combine(_root, "missing")));
    }

    [Fact]
    public async Task Session_list_carries_the_branch_and_reads_it_again_at_each_listing()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        string repository = Repository("listed", "ref: refs/heads/main\n");
        await using JournalReader reader = journal.OpenReader();
        var facts = new SessionFacts(reader, writer.Blobs);
        var folders = new Dictionary<WorkspaceId, string> { [session.WorkspaceId] = repository };
        var view = new SessionListView(static _ => false, static _ => false, static _ => new SessionLabel(), IncludeArchived: false, Folders: folders);

        SessionInfoBody first = Assert.Single(await facts.ListAsync(view, Ct));
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "HEAD"), "ref: refs/heads/release\n", Ct);
        SessionInfoBody second = Assert.Single(await facts.ListAsync(view, Ct));
        SessionInfoBody ungranted = Assert.Single(await facts.ListAsync(view with { Folders = new Dictionary<WorkspaceId, string>() }, Ct));

        Assert.Equal((true, "main"), (first.Repository, first.Branch));
        Assert.Equal((true, "release"), (second.Repository, second.Branch));
        Assert.Equal(((bool?)null, (string?)null), (ungranted.Repository, ungranted.Branch));
    }

    private string Repository(string name, string head)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        string git = Directory.CreateDirectory(Path.Combine(folder, ".git")).FullName;
        File.WriteAllText(Path.Combine(git, "HEAD"), head);
        return folder;
    }
}
