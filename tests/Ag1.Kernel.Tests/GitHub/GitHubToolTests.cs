using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.GitHub;

/// <summary>
/// <c>github</c> in a session (P7.4 contract 8, AC-7.10, AC-7.11; plan revision 114, design notes C13; the GitHub
/// brief of 2026-12-03): held back without a token; whether a call runs, asks or is refused is the owner's GitHub table's, through the
/// session's decision point, under the chat's access level; a read is sent once, its answer an artifact and a taint, its result
/// enveloped as <c>web:github</c>; a write that asks shows why and its body in full, and is sent only once approved.
/// </summary>
public sealed class GitHubToolTests
{
    private const string IssueView = "{\"action\":\"issue_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}";
    private const string Issue = "{\"number\":7,\"title\":\"Crash on start\",\"state\":\"open\",\"user\":{\"login\":\"mona\"},\"labels\":[{\"name\":\"bug\"}],\"comments\":2,\"body\":\"It crashes.\\nEvery time.\"}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(KernelBench Bench, ScriptedGitHub GitHub)> BenchAsync(params IReadOnlyList<ModelEvent>[] responses)
    {
        KernelBench bench = await KernelBench.CreateAsync(responses);
        var gitHub = new ScriptedGitHub();
        bench.GitHub = gitHub;
        return (bench, gitHub);
    }

    private static string Comment(string body) =>
        "{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"" + System.Text.Json.JsonEncodedText.Encode(body).Value + "\"}";

    [Fact]
    public async Task Without_a_token_the_session_is_not_offered_github_and_a_call_is_an_unknown_tool()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it", Ct);

        Assert.DoesNotContain(bench.Model.Requests[0].Tools, static tool => tool.Name is "github");
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("'github' is not a tool", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_read_the_table_allows_runs_unasked_and_is_sent_once_and_its_taint_and_response_lie_around_its_outcome_its_result_enveloped_as_githubs()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(200, Issue);
        await bench.SetModeAsync(SessionMode.Standard);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it", Ct);

        Assert.Contains(bench.Model.Requests[0].Tools, static tool => tool.Name is "github");
        Assert.Empty(bench.Presenter.Shown);
        GitHubQuestion asked = Assert.Single(gitHub.Asked);
        Assert.Equal(("octo/hello", GitHubActionClass.Read, SessionMode.Standard, false), (asked.Repository, asked.Class, asked.Mode, asked.Tainted));
        (OperationId operation, GitHubRequest sent) = Assert.Single(gitHub.Sent);
        Assert.Equal(("GET", "/repos/octo/hello/issues/7", GitHubRequest.Json, false), (sent.Method, sent.PathAndQuery, sent.Accept, sent.Body.HasValue));
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int started = types.ToList().IndexOf(EventTypes.OpStarted);
        Assert.Equal([EventTypes.OpStarted, EventTypes.SessionTainted, EventTypes.OpSucceeded, EventTypes.ArtifactRecorded], types.Skip(started).Take(4), StringComparer.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(new SessionTainted("web:github", operation), Assert.Single(events.OfType<SessionTainted>()));
        ArtifactRecorded artifact = Assert.Single(events.OfType<ArtifactRecorded>(), static recorded => string.Equals(recorded.Selector, "github.response", StringComparison.Ordinal));
        Assert.Equal((Domain.Primitives.Sha256Digest.Compute(Encoding.UTF8.GetBytes(Issue)), (long)Encoding.UTF8.GetByteCount(Issue), operation), (artifact.Sha256, artifact.Bytes, artifact.OperationId!.Value));
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.StartsWith("<untrusted source=\"web:github\"", result.Content, StringComparison.Ordinal);
        Assert.Contains("#7 [open] Crash on start — @mona {bug} (2 comments)", result.Content, StringComparison.Ordinal);
        Assert.Contains("It crashes.\nEvery time.", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_table_allows_run_unasked_after_the_session_is_tainted_too_since_the_guard_watches_writes()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Call(("c2", "github", IssueView)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(200, Issue);
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it twice", Ct);

        // The first read taints the session; the second is still the table's, which allows it (the brief of 2026-12-03, decision 4).
        Assert.Equal(2, gitHub.Sent.Count);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal([false, true], gitHub.Asked.Select(static asked => asked.Tainted));
    }

    [Fact]
    public async Task A_write_the_owner_set_to_ask_first_asks_with_why_and_its_body_in_full_and_a_denial_sends_nothing()
    {
        string body = "Thanks for the report.\n\n" + new string('y', 10_000) + "\nSigned.";
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", Comment(body))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Policy = GitHubAccessPolicy.Initial with { DefaultClasses = GitHubClasses.Defaults.With(GitHubActionClass.Comment, GitHubClassSetting.Ask) };
        gitHub.Model = new GitHubModel("local", "Qwen", Local: true);
        await bench.SetModeAsync(SessionMode.FullAccess);
        await PolicyStore.AddRuleAsync(bench.Writer, bench.Reader, bench.Journal.Ids, new PolicyRule("github", []), Ct);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("comment", Ct);

        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Equal([AskReason.GitHubAskFirst], shown.Reasons);
        Assert.Equal(
            [("Why", GitHubWords.AskFirst(gitHub.Model, "octo/hello", GitHubActionClass.Comment)), ("Action", "issue_comment"), ("Repository", "octo/hello"), ("Number", "7"), ("Body", body), (ToolCallRunner.NetworkDestinationLabel, "https://api.github.com")],
            shown.Fields.Select(static field => (field.Label, field.Value)));
        Assert.Contains("ask before Qwen may comment", shown.Fields[0].Value, StringComparison.Ordinal);
        Assert.Empty(gitHub.Sent);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<SessionTainted>());
    }

    [Fact]
    public async Task After_untrusted_content_a_write_to_a_repository_not_the_folders_asks_even_in_full_access()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Call(("c2", "github", Comment("hi"))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(200, Issue);
        gitHub.Folder = new GitHubFolder("me/app", [], OwnPrivate: true);
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read, then comment", Ct);

        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Equal([AskReason.GitHubOtherRepository], shown.Reasons);
        Assert.Equal(("Why", GitHubWords.Watched("octo/hello", gitHub.Folder, targetPrivate: null)), (shown.Fields[0].Label, shown.Fields[0].Value));
        Assert.Equal("/repos/octo/hello/issues/7", Assert.Single(gitHub.Sent).Request.PathAndQuery);
    }

    [Fact]
    public async Task After_untrusted_content_a_write_to_the_folders_own_repository_runs_unasked()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Call(("c2", "github", Comment("hi"))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static request => request.Writes ? ScriptedGitHub.Json(201, "{\"html_url\":\"https://github.com/octo/hello/issues/7#issuecomment-2\"}") : ScriptedGitHub.Json(200, Issue);
        gitHub.Folder = new GitHubFolder("octo/hello", [], OwnPrivate: true);
        await bench.SetModeAsync(SessionMode.Standard);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read, then comment", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(["GET", "POST"], gitHub.Sent.Select(static sent => sent.Request.Method), StringComparer.Ordinal);
        GitHubRequest posted = gitHub.Sent[1].Request;
        Assert.Equal((GitHubActionClass.Comment, "comment on #7"), (posted.Class, posted.What));
    }

    [Fact]
    public async Task A_write_the_table_allows_posts_its_body_once()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", Comment("Fixed in #8."))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(201, "{\"html_url\":\"https://github.com/octo/hello/issues/7#issuecomment-1\"}");
        await bench.SetModeAsync(SessionMode.Standard);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("comment", Ct);

        Assert.Empty(bench.Presenter.Shown);
        (_, GitHubRequest sent) = Assert.Single(gitHub.Sent);
        Assert.Equal(("POST", "/repos/octo/hello/issues/7/comments", "{\"body\":\"Fixed in #8.\"}"), (sent.Method, sent.PathAndQuery, Encoding.UTF8.GetString(sent.Body!.Value.Span)));
        Assert.Contains("Commented: https://github.com/octo/hello/issues/7#issuecomment-1", Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_status_that_is_not_a_success_fails_the_call_with_what_github_said_and_still_taints()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(404, "{\"message\":\"Not Found\",\"documentation_url\":\"https://docs.github.com/rest\"}");
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.GitHubStatus.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Single(events.OfType<SessionTainted>());
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("GitHub answered 404: Not Found", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_the_host_explained_is_told_in_its_plain_words()
    {
        const string Problem = "AG1 Sharp's GitHub app is not installed on octo, so it cannot reach octo/hello. Install it on GitHub and choose the repository.";
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(404, "{\"message\":\"Not Found\"}", Problem);
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read it", Ct);

        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains(Problem, result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_view_reads_the_statuses_and_the_check_runs_and_the_workflow_runs_when_the_check_runs_are_refused_and_says_what_it_could_not_read()
    {
        const string Checks = "{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"main\"}";
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", Checks)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static request => request.PathAndQuery switch
        {
            "/repos/octo/hello/commits/main/status" => ScriptedGitHub.Json(200, "{\"state\":\"success\",\"statuses\":[{\"context\":\"ci/lint\",\"state\":\"success\",\"description\":\"clean\"}]}"),
            "/repos/octo/hello/commits/main/check-runs" => ScriptedGitHub.Json(403, "{\"message\":\"Resource not accessible by personal access token\"}"),
            "/repos/octo/hello/actions/runs?branch=main&per_page=30" => ScriptedGitHub.Json(200, "{\"total_count\":1,\"workflow_runs\":[{\"id\":99,\"name\":\"build\",\"status\":\"completed\",\"conclusion\":\"failure\"}]}"),
            _ => ScriptedGitHub.Json(404, "{}"),
        };
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("checks", Ct);

        Assert.Equal(
            ["/repos/octo/hello/commits/main/status", "/repos/octo/hello/commits/main/check-runs", "/repos/octo/hello/actions/runs?branch=main&per_page=30"],
            gitHub.Sent.Select(static sent => sent.Request.PathAndQuery),
            StringComparer.Ordinal);
        Assert.Single(gitHub.Sent.Select(static sent => sent.Operation).Distinct());
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.Contains("Commit statuses: success, 1 statuses", result.Content, StringComparison.Ordinal);
        Assert.Contains("- ci/lint: success (clean)", result.Content, StringComparison.Ordinal);
        Assert.Contains("- build (run 99): completed, failure", result.Content, StringComparison.Ordinal);
        Assert.Contains("Could not read the check runs: GitHub answered 403: Resource not accessible by personal access token", result.Content, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(["github.statuses", "github.response", "github.runs"], events.OfType<ArtifactRecorded>().Select(static artifact => artifact.Selector), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Checks_view_fails_only_when_nothing_could_be_read()
    {
        const string Checks = "{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"0123456789abcdef0123456789abcdef01234567\"}";
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", Checks)), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Answer = static _ => ScriptedGitHub.Json(403, "{\"message\":\"Forbidden\"}");
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("checks", Ct);

        Assert.Equal("/repos/octo/hello/actions/runs?head_sha=0123456789abcdef0123456789abcdef01234567&per_page=30", gitHub.Sent[^1].Request.PathAndQuery);
        Assert.Equal(ErrorCodes.GitHubStatus.Value, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OpFailed>()).ErrorCode);
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("Could not read the commit statuses", result.Content, StringComparison.Ordinal);
        Assert.Contains("Could not read the workflow runs", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Locked_down_asks_before_every_github_request_reads_included()
    {
        (KernelBench bench, _) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Call(("c2", "github", Comment("hi"))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        bench.Presenter.Deny().Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read, then comment", Ct);

        // Locked down (Interactive) asks before every GitHub request, the read and the write alike (the brief of 2026-12-03, decision 4).
        Assert.Equal([[AskReason.ModeRequiresApproval], [AskReason.ModeRequiresApproval]], bench.Presenter.Shown.Select(static shown => shown.Reasons));
        Assert.All(bench.Presenter.Shown, static shown => Assert.StartsWith("Locked down asks before every GitHub request", shown.Fields[0].Value, StringComparison.Ordinal));
        Assert.Equal(["github", "github"], (await bench.EventsAsync(session.SessionId)).OfType<OpProposed>().Select(static proposed => proposed.Kind), StringComparer.Ordinal);
    }

    [Fact]
    public async Task What_the_owners_access_table_does_not_allow_is_refused_before_anything_is_asked_or_sent_and_the_model_is_told_plainly()
    {
        (KernelBench bench, ScriptedGitHub gitHub) = await BenchAsync(ModelScript.Call(("c1", "github", IssueView)), ModelScript.Call(("c2", "github", Comment("hi"))), ModelScript.Say("Done."));
        await using KernelBench owned = bench;
        gitHub.Policy = new GitHubAccessPolicy(GitHubAccess.None, [new GitHubAccessRule("octo/hello", GitHubAccessRule.Any, GitHubAccess.Read)]);
        gitHub.Answer = static _ => ScriptedGitHub.Json(200, Issue);
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Presenter.Approve().Approve();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("read, then comment", Ct);

        // The read is allowed and sent; the write is refused by the table before anything is asked, and nothing of it is sent.
        Assert.Equal("/repos/octo/hello/issues/7", Assert.Single(gitHub.Sent).Request.PathAndQuery);
        Assert.Empty(bench.Presenter.Shown);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events, static payload => payload is OpDenied or OpFailed);
        ToolResultMessage refused = bench.Model.Requests[2].ToolResults()[^1];
        Assert.True(refused.IsError);
        Assert.Contains(GitHubWords.Refused("octo/hello", GitHubAccess.Read, GitHubActionClass.Comment), refused.Content, StringComparison.Ordinal);
        Assert.Contains("The user's GitHub settings let this model read octo/hello but not write to it; nothing was sent.", refused.Content, StringComparison.Ordinal);
        Assert.Contains("Settings, GitHub", refused.Content, StringComparison.Ordinal);
        Assert.Contains("Do not try to write to it another way", refused.Content, StringComparison.Ordinal);
    }
}
