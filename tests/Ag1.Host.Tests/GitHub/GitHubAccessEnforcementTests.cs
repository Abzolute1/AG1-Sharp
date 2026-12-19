using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Host.GitHub;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The owner's access table in the Host (2026-12-03): every GitHub request of a session is asked of the table for the session's model as
/// it is at that request, and one the table does not allow is refused before anything leaves; a change of the table applies to the next
/// request; every request a model caused is recorded for the owner, with its repository, model, result and link.
/// </summary>
public sealed class GitHubAccessEnforcementTests
{
    private static readonly GitHubRequest Comment = new("POST", "/repos/octo/hello/issues/7/comments", GitHubRequest.Json, "{\"body\":\"hi\"}"u8.ToArray(), GitHubActionClass.Comment, "comment on #7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<GitHubRig> RigAsync()
    {
        var rig = new GitHubRig();
        await rig.ConnectAsync(GitHubWays.Token, "github_pat_0123456789");
        return rig;
    }

    private static GitHubApi Api(GitHubRig rig, Func<GitHubAccessPolicy> policy, Func<GitHubModel?> model, GitHubFolder? folder = null) =>
        new(rig.Parts.Client, policy, model, folder ?? GitHubFolder.None, rig.Parts.Known, rig.Parts.Activity, "ses_1", rig.Time);

    [Fact]
    public async Task A_repository_the_table_blocks_is_refused_before_any_request_and_one_it_allows_is_sent()
    {
        using GitHubRig rig = await RigAsync();
        var policy = new GitHubAccessPolicy(GitHubAccess.Write, [new GitHubAccessRule("octo/secret", "*", GitHubAccess.None)]);
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello"), 200, "{\"private\":true}");
        GitHubApi api = Api(rig, () => policy, static () => null);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => api.SendAsync(new OperationId(1), new GitHubRequest("GET", "/repos/octo/secret/issues", GitHubRequest.Json), Ct));
        Assert.Empty(rig.Web.Requests);
        GitHubResponse allowed = await api.SendAsync(new OperationId(2), new GitHubRequest("GET", "/repos/octo/hello", GitHubRequest.Json), Ct);

        Assert.Equal(ErrorCodes.GitHubAccessDenied, refused.Code);
        Assert.Equal(GitHubWords.Refused("octo/secret", GitHubAccess.None, GitHubActionClass.Read), refused.Message);
        Assert.Equal(200, allowed.Status);
        Assert.Single(rig.Web.Requests);
        Assert.True(rig.Parts.Known.Private("octo/hello"));
    }

    [Fact]
    public async Task A_model_with_read_only_cannot_write_and_another_model_can_and_a_change_applies_to_the_next_request()
    {
        using GitHubRig rig = await RigAsync();
        GitHubAccessStore store = rig.Parts.Access;
        store.Set(new("write", [new("*", "claude-opus-5-5", "read")]));
        GitHubModel model = new("anthropic", "claude-opus-5-5", Local: false);
        GitHubApi opus = Api(rig, () => store.Policy, () => model);
        GitHubApi qwen = Api(rig, () => store.Policy, static () => new GitHubModel("local", "qwen", Local: true));
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/issues/7/comments"), 201, "{\"html_url\":\"https://github.com/octo/hello/issues/7#issuecomment-1\"}");

        Ag1Exception readOnly = await Assert.ThrowsAsync<Ag1Exception>(() => opus.SendAsync(new OperationId(1), Comment, Ct));
        GitHubResponse written = await qwen.SendAsync(new OperationId(2), Comment, Ct);
        store.Set(new("write", [new("*", "local", "none")]));
        GitHubVerdict nowBlocked = qwen.Decide(new GitHubQuestion("octo/hello", GitHubActionClass.Read, SessionMode.Standard, Tainted: false));

        Assert.Contains("let this model read octo/hello but not write to it", readOnly.Message, StringComparison.Ordinal);
        Assert.Equal(201, written.Status);
        Assert.Equal((GitHubOutcome.Refuse, GitHubWords.Refused("octo/hello", GitHubAccess.None, GitHubActionClass.Read)), (nowBlocked.Outcome, nowBlocked.Sentence));
        Assert.Equal(GitHubOutcome.Run, opus.Decide(new GitHubQuestion("octo/hello", GitHubActionClass.Read, SessionMode.Standard, Tainted: false)).Outcome);
        Assert.Single(rig.Web.Requests);
    }

    [Fact]
    public async Task A_cap_lower_than_a_rule_wins_and_a_class_set_off_is_refused_here_too()
    {
        using GitHubRig rig = await RigAsync();
        GitHubAccessStore store = rig.Parts.Access;
        store.Set(new(
            "write",
            [new("octo/hello", "*", "write", new Dictionary<string, string>(StringComparer.Ordinal) { ["comment"] = "off" })],
            Caps: new GitHubCapsBody("read", "write")));
        GitHubApi local = Api(rig, () => store.Policy, static () => new GitHubModel("local", "qwen", Local: true));
        GitHubApi cloud = Api(rig, () => store.Policy, static () => new GitHubModel("anthropic", "opus", Local: false));

        Ag1Exception capped = await Assert.ThrowsAsync<Ag1Exception>(() => local.SendAsync(new OperationId(1), Comment, Ct));
        Ag1Exception off = await Assert.ThrowsAsync<Ag1Exception>(() => cloud.SendAsync(new OperationId(2), Comment, Ct));

        Assert.Equal(GitHubWords.Refused("octo/hello", GitHubAccess.Read, GitHubActionClass.Comment), capped.Message);
        Assert.Equal(GitHubWords.Refused("octo/hello", GitHubAccess.Write, GitHubActionClass.Comment), off.Message);
        Assert.Empty(rig.Web.Requests);
    }

    [Fact]
    public async Task Decide_is_the_one_decision_point_with_the_folder_the_model_and_what_is_known_of_the_repository()
    {
        using GitHubRig rig = await RigAsync();
        rig.Parts.Known.Saw(rig.Parts.Tokens.Account, "me/app", isPrivate: true);
        rig.Parts.Known.Saw(rig.Parts.Tokens.Account, "octo/hello", isPrivate: false);
        GitHubApi api = Api(rig, static () => GitHubAccessPolicy.Initial, static () => new GitHubModel("local", "Qwen", Local: true), new GitHubFolder("me/app", ["octo/hello"]));

        GitHubVerdict own = api.Decide(new GitHubQuestion("me/app", GitHubActionClass.Comment, SessionMode.Standard, Tainted: true));
        GitHubVerdict upstream = api.Decide(new GitHubQuestion("octo/hello", GitHubActionClass.Comment, SessionMode.Standard, Tainted: true));
        GitHubVerdict merge = api.Decide(new GitHubQuestion("me/app", GitHubActionClass.Merge, SessionMode.FullAccess, Tainted: false));
        GitHubVerdict force = api.Decide(new GitHubQuestion("me/app", GitHubActionClass.Push, SessionMode.FullAccess, Tainted: false, new GitHubPush("main", DefaultBranch: true, Forced: true)));

        Assert.Equal(GitHubOutcome.Run, own.Outcome);
        Assert.Equal(GitHubOutcome.Ask, upstream.Outcome);
        Assert.Contains("is public while this folder's repository me/app is private", upstream.Sentence, StringComparison.Ordinal);
        Assert.Equal((GitHubOutcome.Ask, GitHubWords.AskFirst(new GitHubModel("local", "Qwen", Local: true), "me/app", GitHubActionClass.Merge)), (merge.Outcome, merge.Sentence));
        Assert.StartsWith("Your GitHub settings ask before Qwen may merge", merge.Sentence, StringComparison.Ordinal);
        Assert.Equal(GitHubOutcome.Refuse, force.Outcome);
    }

    [Fact]
    public async Task Every_request_a_model_caused_is_recorded_with_its_repository_model_result_and_link()
    {
        using GitHubRig rig = await RigAsync();
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/issues/7/comments"), 201, "{\"html_url\":\"https://github.com/octo/hello/issues/7#issuecomment-1\"}");
        rig.Web.Serve(GitHubRig.Api("/repos/octo/hello/issues/8"), 404, "{\"message\":\"Not Found\"}");
        var policy = new GitHubAccessPolicy(GitHubAccess.Write, [new GitHubAccessRule("octo/secret", "*", GitHubAccess.None)]);
        GitHubApi api = Api(rig, () => policy, static () => new GitHubModel("local", "Qwen", Local: true));

        _ = await api.SendAsync(new OperationId(1), Comment, Ct);
        _ = await api.SendAsync(new OperationId(2), new GitHubRequest("GET", "/repos/octo/hello/issues/8", GitHubRequest.Json), Ct);
        _ = await Assert.ThrowsAsync<Ag1Exception>(() => api.SendAsync(new OperationId(3), new GitHubRequest("GET", "/repos/octo/secret", GitHubRequest.Json), Ct));

        GitHubActivityBody all = rig.Parts.Activity.List(new GitHubActivityListBody());
        Assert.Equal(3, all.Total);
        GitHubActivityEntryBody refused = all.Entries[0];
        GitHubActivityEntryBody missing = all.Entries[1];
        GitHubActivityEntryBody written = all.Entries[2];
        Assert.Equal(("octo/secret", false, (int?)null), (refused.Repository, refused.Write, refused.Status));
        Assert.StartsWith("The user's GitHub settings do not let this model use octo/secret", refused.Result, StringComparison.Ordinal);
        Assert.Equal(("GitHub answered 404: Not Found", 404, (string?)null), (missing.Result, missing.Status, missing.Link));
        Assert.Equal(("octo/hello", "Comment on #7", "Done", true, "Qwen", "ses_1", 201, "https://github.com/octo/hello/issues/7#issuecomment-1"), (written.Repository, written.What, written.Result, written.Write, written.Model, written.SessionId, written.Status, written.Link));
        Assert.Equal(2, rig.Parts.Activity.List(new GitHubActivityListBody(Repository: "OCTO/hello")).Total);
        Assert.Empty(rig.Parts.Activity.List(new GitHubActivityListBody(Model: "opus")).Entries);
    }
}
