using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.GitHub;

/// <summary>
/// The <c>github</c> tool's push, fetch, pull and clone in a session (GitHub stage 2): a push first reads, contained, what it would send;
/// then asks GitHub which branch is the default, never guessing from the name; then puts the push with those facts to the decision point,
/// shows its commits and files when it asks, and hands the Host the commits' bytes and the bundle. A pull reads what the folder has, has the
/// Host fetch into the container's scratch folder under a name the Kernel chose, takes it in at T2, and taints; a clone links the folder.
/// </summary>
public sealed class GitHubGitFlowTests
{
    private static readonly byte[] Bundle = Encoding.ASCII.GetBytes("# v2 git bundle\nscripted\n\nPACK");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_push_of_a_branch_that_is_not_the_default_runs_as_the_table_allows_and_hands_the_host_the_commits_and_the_bundle()
    {
        (KernelBench bench, ScriptedGitHub gitHub, string commit) = await PushBenchAsync("feature", "{\"action\":\"push\",\"owner\":\"octo\",\"repo\":\"hello\"}");
        await using KernelBench owned = bench;
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("push it", Ct);

        Assert.Empty(bench.Presenter.Shown);
        GitHubQuestion asked = Assert.Single(gitHub.Asked);
        Assert.Equal((GitHubActionClass.Push, new GitHubPush("feature", false, false)), (asked.Class, asked.Push));
        GitHubPushOrder order = Assert.Single(gitHub.Pushes);
        Assert.Equal(("octo/hello", "feature", commit, false), (order.Repository, order.Branch, order.Commit, order.Forced));
        Assert.Equal(commit, Assert.Single(order.Commits).Id);
        Assert.Equal(Bundle, order.Pack.ToArray());
        ToolHostCall outgoing = Assert.Single(bench.Tools.Calls, static call => call.Tool is "gitwire");
        Assert.Equal(ContainmentTier.ReadOnly, outgoing.Tier);
        Assert.Contains("Pushed feature.", Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whether_the_branch_is_the_default_is_githubs_answer_not_its_name()
    {
        (KernelBench bench, ScriptedGitHub gitHub, _) = await PushBenchAsync("main", "{\"action\":\"push\",\"owner\":\"octo\",\"repo\":\"hello\"}");
        await using KernelBench owned = bench;
        gitHub.DefaultBranch = "trunk";
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("push it", Ct);

        Assert.Equal(new GitHubPush("main", false, false), Assert.Single(gitHub.Asked).Push);
        Assert.Single(gitHub.Pushes);
    }

    [Fact]
    public async Task A_push_to_the_branch_github_names_the_default_is_refused_by_the_first_table_and_nothing_is_sent()
    {
        (KernelBench bench, ScriptedGitHub gitHub, _) = await PushBenchAsync("release", "{\"action\":\"push\",\"owner\":\"octo\",\"repo\":\"hello\"}");
        await using KernelBench owned = bench;
        gitHub.DefaultBranch = "release";
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("push it", Ct);

        GitHubQuestion asked = Assert.Single(gitHub.Asked);
        Assert.Equal((GitHubActionClass.PushDefault, new GitHubPush("release", true, false)), (asked.EffectiveClass, asked.Push));
        Assert.Empty(gitHub.Pushes);
        Assert.Empty(bench.Presenter.Shown);
        Assert.True(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
    }

    [Fact]
    public async Task A_push_the_owner_set_to_ask_shows_the_branch_the_commits_and_the_files_and_a_forced_one_is_its_own_class()
    {
        (KernelBench bench, ScriptedGitHub gitHub, string commit) = await PushBenchAsync("feature", "{\"action\":\"push\",\"owner\":\"octo\",\"repo\":\"hello\",\"force\":true}");
        await using KernelBench owned = bench;
        gitHub.Policy = GitHubAccessPolicy.Initial with { DefaultClasses = GitHubClasses.Defaults.With(GitHubActionClass.ForcePush, GitHubClassSetting.Ask) };
        await bench.SetModeAsync(SessionMode.Standard);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("force it", Ct);

        GitHubQuestion asked = Assert.Single(gitHub.Asked);
        Assert.Equal((GitHubActionClass.ForcePush, new GitHubPush("feature", false, true)), (asked.EffectiveClass, asked.Push));
        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Dictionary<string, string> fields = shown.Fields.ToDictionary(static field => field.Label, static field => field.Value, StringComparer.Ordinal);
        Assert.Equal("feature", fields["Branch"]);
        Assert.Equal("1:\n" + commit[..7] + " Add the parser", fields["Commits"]);
        Assert.Equal("2: src/parser.cs, README.md", fields["Files changed"]);
        Assert.Equal("https://github.com", fields[Execution.ToolCallRunner.NetworkDestinationLabel]);
        Assert.Empty(gitHub.Pushes);
    }

    [Fact]
    public async Task A_pull_reads_the_folders_commits_has_the_host_fetch_under_a_chosen_name_takes_it_in_at_t2_and_taints()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await GitBenchAsync("{\"action\":\"pull\",\"owner\":\"octo\",\"repo\":\"hello\",\"branch\":\"main\"}");
        await using KernelBench owned = bench;
        string have = new('a', 40);
        bench.Tools.On("gitwire", call => ValueTask.FromResult(call.Text("op") switch
        {
            "haves" => ScriptedToolHost.Succeeded(call, "{\"haves\":[\"" + have + "\"]}"),
            _ => ScriptedToolHost.Succeeded(call, "{\"source\":\"web:github\",\"text\":\"Fetched 1 branch of octo/hello into origin.\\nMoved main forward to origin/main.\\n\"}", EffectCertainty.Committed),
        }));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("pull", Ct);

        GitHubFetchOrder fetch = Assert.Single(gitHub.Fetches);
        Assert.Equal(("octo/hello", "main", have), (fetch.Repository, fetch.Branch, Assert.Single(fetch.Haves)));
        Assert.Matches(new Regex("^ag1-fetch-[0-9a-f]{32}$", RegexOptions.None, TimeSpan.FromSeconds(1)), fetch.Name);
        ToolHostCall[] calls = [.. bench.Tools.Calls.Where(static call => call.Tool is "gitwire")];
        Assert.Equal([ContainmentTier.ReadOnly, ContainmentTier.Write], calls.Select(static call => call.Tier));
        Assert.Equal("{\"op\":\"incoming\",\"mode\":\"pull\",\"name\":\"" + fetch.Name + "\",\"repository\":\"octo/hello\"}", Encoding.UTF8.GetString(calls[1].ArgsCanonical.Span));
        Assert.Contains(await bench.EventsAsync(session.SessionId), static payload => payload is SessionTainted { Source: "web:github" });
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.StartsWith("<untrusted source=\"web:github\"", result.Content, StringComparison.Ordinal);
        Assert.Contains("Fetched 1 branch of octo/hello into origin.\nMoved main forward to origin/main.\n", result.Content, StringComparison.Ordinal);
        Assert.Empty(gitHub.Linked);
    }

    [Fact]
    public async Task A_clone_reads_nothing_first_and_links_the_folder_so_push_needs_no_repository()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await GitBenchAsync("{\"action\":\"clone\",\"owner\":\"octo\",\"repo\":\"hello\"}");
        await using KernelBench owned = bench;
        bench.Tools.On("gitwire", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{\"source\":\"web:github\",\"text\":\"Cloned octo/hello into this folder, on main.\\n\"}", EffectCertainty.Committed)));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("clone", Ct);

        Assert.Null(Assert.Single(gitHub.Fetches).Branch);
        Assert.Contains("\"mode\":\"clone\"", Encoding.UTF8.GetString(Assert.Single(bench.Tools.Calls, static call => call.Tool is "gitwire").ArgsCanonical.Span), StringComparison.Ordinal);
        Assert.Equal(["octo/hello"], gitHub.Linked);
        Assert.Equal("octo/hello", gitHub.Folder.Own);
    }

    [Fact]
    public async Task Without_git_in_a_granted_toolchain_nothing_is_read_or_sent()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await GitBenchAsync("{\"action\":\"pull\",\"owner\":\"octo\",\"repo\":\"hello\"}");
        await using KernelBench owned = bench;
        bench.Tools.Toolchain.Clear();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("pull", Ct);

        Assert.DoesNotContain(bench.Tools.Calls, static call => call.Tool is "gitwire");
        Assert.Empty(gitHub.Fetches);
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("git.exe, which is in no toolchain granted", result.Content, StringComparison.Ordinal);
    }

    private static async Task<(KernelBench Bench, ScriptedGitHub GitHub)> GitBenchAsync(string arguments)
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await GitHubStageTwoToolTests.BenchAsync(ModelScript.Call(("c1", "github", arguments)), ModelScript.Say("Done."));
        bench.Tools.Toolchain["git.exe"] = ScriptedToolHost.Pinned("program:git.exe", @"C:\Program Files\Git\cmd\git.exe");
        return (bench, gitHub);
    }

    /// <summary>A session whose folder is on <paramref name="branch"/>, one commit ahead of GitHub, touching two files.</summary>
    private static async Task<(KernelBench Bench, ScriptedGitHub GitHub, string Commit)> PushBenchAsync(string branch, string arguments)
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await GitBenchAsync(arguments);
        byte[] raw = Encoding.ASCII.GetBytes("tree " + new string('b', 40) + "\nparent " + new string('a', 40) + "\nauthor Mona <mona@example.invalid> 1764756000 +0000\ncommitter Mona <mona@example.invalid> 1764756000 +0000\n\nAdd the parser\n");
        string commit = GitCommits.NameOf("commit", raw);
        byte[] batch = [.. Encoding.ASCII.GetBytes(commit + " commit " + raw.Length + "\n"), .. raw, (byte)'\n'];
        bench.Tools.On("gitwire", async call =>
        {
            await call.Output.WriteAsync(new ToolOutputChunk("commits", batch, Seq: 0), call.Cancellation);
            await call.Output.WriteAsync(new ToolOutputChunk("pack", Bundle, Seq: 1), call.Cancellation);
            return ScriptedToolHost.Succeeded(
                call,
                "{\"branch\":\"" + branch + "\",\"head\":\"" + commit + "\",\"commits\":1,\"files\":2,\"changed\":[\"src/parser.cs\",\"README.md\"]}",
                streams: [new StreamSummary("commits", batch.Length, new Sha256Digest(SHA256.HashData(batch))), new StreamSummary("pack", Bundle.Length, new Sha256Digest(SHA256.HashData(Bundle)))]);
        });
        return (bench, gitHub, commit);
    }
}
