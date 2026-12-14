using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// The GitHub bodies of 2026-12-03 on the wire (<see cref="IpcJsonContext"/>): the status with how it is connected, what it may do, its
/// renewal, installations, pages and what is left after a disconnect; the access table with the default's classes and the caps; the
/// record of what models did. Each reads back to what was written, under the member names the desktop and the CLI expect, and a body of
/// an older Host without the new members still reads. The table also goes to and from the decision's own form
/// (<see cref="GitHubAccessBodies"/>), and a word that names nothing is refused with AG1-GH-007 and changes nothing.
/// </summary>
public sealed class GitHubBodiesTests
{
    [Fact]
    public void A_connected_status_with_every_new_member_reads_back_whole()
    {
        var status = new GitHubStatusBody(
            Connected: true,
            Summary: "Connected as octocat with AG1 Sharp's GitHub app",
            Scopes: [],
            Ways: [new GitHubWayBody(GitHubWays.Device, "AG1 Sharp's GitHub app", true, "Sign in on GitHub with a one-time code.")],
            Login: "octocat",
            Name: "The Octocat",
            Way: GitHubWays.Device,
            TokenKind: "GitHub app user token",
            ExpiresAt: "2026-12-03T20:00:00Z",
            ConnectedAt: "2026-12-03T12:00:00Z",
            CheckedAt: "2026-12-03T12:05:00Z",
            Problem: "GitHub no longer accepts the sign-in.",
            WayWords: "AG1 Sharp's GitHub app",
            Permissions: "Read code, issues and pull requests; write issues and pull requests",
            Renews: true,
            Installations: [new GitHubInstallationBody(42, "octocat", false, false, "Your account: 4 repositories", "https://github.com/settings/installations/42", 4), new GitHubInstallationBody(43, "acme", true, true, "acme: all repositories", "https://github.com/organizations/acme/settings/installations/43")],
            Links: [new GitHubLinkBody("Remove the app's access on GitHub", "https://github.com/settings/apps/authorizations")],
            Next: "The app stays installed on GitHub; remove it there.");

        (string written, GitHubStatusBody read) = RoundTrip(status, IpcJsonContext.Default.GitHubStatusBody);

        Assert.Equal(status with { Scopes = read.Scopes, Ways = read.Ways, Installations = read.Installations, Links = read.Links }, read);
        Assert.Equal(status.Ways, read.Ways);
        Assert.Equal(status.Installations, read.Installations);
        Assert.Equal(status.Links, read.Links);
        foreach (string member in (string[])["\"wayWords\":", "\"permissions\":", "\"renews\":true", "\"installations\":", "\"changePage\":", "\"allRepositories\":true", "\"organization\":true", "\"links\":", "\"page\":", "\"next\":"])
        {
            Assert.Contains(member, written, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// FAILS on purpose until the contract is fixed (found 2026-12-03): <see cref="GitHubInstallationBody"/>'s <c>Repositories</c> is null
    /// for an installation on every repository, the context leaves a null member out when it writes, and it requires every constructor
    /// parameter without a default when it reads. So the Host writes a status that neither the CLI nor the desktop can read back.
    /// </summary>
    [Fact]
    public void An_installation_on_every_repository_is_written_without_a_count_and_still_reads()
    {
        var installation = new GitHubInstallationBody(43, "acme", Organization: true, AllRepositories: true, "acme: all repositories", "https://github.com/organizations/acme/settings/installations/43", Repositories: null);
        var status = new GitHubStatusBody(true, "Connected as octocat", [], [], Installations: [installation]);

        string written = JsonSerializer.Serialize(status, IpcJsonContext.Default.GitHubStatusBody);

        Assert.DoesNotContain("\"repositories\"", written, StringComparison.Ordinal);
        Assert.Equal(installation, Assert.Single(JsonSerializer.Deserialize(written, IpcJsonContext.Default.GitHubStatusBody)!.Installations!));
    }

    [Fact]
    public void A_status_of_an_older_host_without_the_new_members_still_reads_and_none_are_written_when_absent()
    {
        const string older = """{"connected":false,"summary":"Not connected","scopes":[],"ways":[{"id":"cli","label":"Sign in with the GitHub CLI","available":false,"detail":"Not installed."}]}""";

        GitHubStatusBody read = JsonSerializer.Deserialize(older, IpcJsonContext.Default.GitHubStatusBody)!;
        string written = JsonSerializer.Serialize(read, IpcJsonContext.Default.GitHubStatusBody);

        Assert.False(read.Renews);
        Assert.Null(read.WayWords);
        Assert.Null(read.Installations);
        Assert.Null(read.Links);
        Assert.Null(read.Next);
        Assert.Equal(older.Replace("]}", "],\"renews\":false}", StringComparison.Ordinal), written);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{"connected":false,"summary":"x","scopes":[],"ways":[],"token":"secret"}""", IpcJsonContext.Default.GitHubStatusBody));
    }

    [Fact]
    public void The_access_table_with_default_classes_caps_and_rule_classes_reads_back_whole()
    {
        var body = new GitHubAccessBody(
            "write",
            [new GitHubAccessRuleBody("acme/site", "local", "write", new Dictionary<string, string>(StringComparer.Ordinal) { ["merge"] = "allowed", ["forcePush"] = "ask" }), new GitHubAccessRuleBody("octo/*", "*", "read")],
            "The rule that names a request most exactly decides it.",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["comment"] = "ask" },
            new GitHubCapsBody("read", "write"));

        (string written, GitHubAccessBody read) = RoundTrip(body, IpcJsonContext.Default.GitHubAccessBody);

        Assert.Equal(("write", "The rule that names a request most exactly decides it.", body.Caps), (read.Default, read.Explanation, read.Caps));
        Assert.Equal(body.DefaultClasses, read.DefaultClasses);
        Assert.Equal(2, read.Rules.Count);
        Assert.Equal(body.Rules[0].Classes, read.Rules[0].Classes);
        Assert.Equal(body.Rules[1], read.Rules[1]);
        Assert.Contains("\"defaultClasses\":{\"comment\":\"ask\"}", written, StringComparison.Ordinal);
        Assert.Contains("\"caps\":{\"local\":\"read\",\"cloud\":\"write\"}", written, StringComparison.Ordinal);
        Assert.Contains("\"classes\":{\"merge\":\"allowed\",\"forcePush\":\"ask\"}", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"classes\":null", written, StringComparison.Ordinal);

        // A table of the day before, with no classes and no caps, still reads.
        GitHubAccessBody older = JsonSerializer.Deserialize("""{"default":"read","rules":[{"repository":"*","model":"local","access":"none"}]}""", IpcJsonContext.Default.GitHubAccessBody)!;
        Assert.Null(older.DefaultClasses);
        Assert.Null(older.Caps);
        Assert.Null(older.Rules[0].Classes);
    }

    [Fact]
    public void The_record_of_what_models_did_and_its_request_read_back_whole()
    {
        var request = new GitHubActivityListBody("acme/site", "Qwen", 20);
        var activity = new GitHubActivityBody(
            [
                new GitHubActivityEntryBody("2026-12-03T12:01:00Z", "acme/site", "Commented on issue #12", "Done", true, "Qwen", "ses_1", 201, "https://github.com/acme/site/issues/12#issuecomment-1"),
                new GitHubActivityEntryBody("2026-12-03T12:00:00Z", "acme/site", "Read issue #12", "Refused by your settings", false),
            ],
            Total: 2,
            Kept: 1000);

        (string requested, GitHubActivityListBody readRequest) = RoundTrip(request, IpcJsonContext.Default.GitHubActivityListBody);
        (string written, GitHubActivityBody read) = RoundTrip(activity, IpcJsonContext.Default.GitHubActivityBody);

        Assert.Equal(request, readRequest);
        Assert.Equal("""{"repository":"acme/site","model":"Qwen","limit":20}""", requested);
        Assert.Equal((2, 1000), (read.Total, read.Kept));
        Assert.Equal(activity.Entries, read.Entries);
        Assert.Contains("\"sessionId\":\"ses_1\",\"status\":201,\"link\":\"https://github.com/acme/site/issues/12#issuecomment-1\"", written, StringComparison.Ordinal);
        Assert.Equal(new GitHubActivityListBody(), JsonSerializer.Deserialize("{}", IpcJsonContext.Default.GitHubActivityListBody));
    }

    [Fact]
    public void The_new_methods_are_owner_only_and_change_events_name_the_record()
    {
        Assert.Contains(GitHubMethods.ActivityList, GitHubMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Contains(GitHubMethods.ActivityClear, GitHubMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Equal(GitHubMethods.All.Except([GitHubMethods.Status], StringComparer.Ordinal), GitHubMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Equal(("github.activity.list", "github.activity.clear", "activity"), (GitHubMethods.ActivityList, GitHubMethods.ActivityClear, GitHubChanges.Activity));
    }

    [Fact]
    public void A_table_goes_to_the_decisions_form_and_back_with_its_classes_and_caps()
    {
        GitHubClasses loose = GitHubClasses.Defaults with { Merge = GitHubClassSetting.Allowed, ForcePush = GitHubClassSetting.Ask };
        var policy = new GitHubAccessPolicy(
            GitHubAccess.Write,
            [new GitHubAccessRule("acme/site", "local", GitHubAccess.Write, loose), new GitHubAccessRule("octo/*", "*", GitHubAccess.None)],
            GitHubClasses.Defaults with { Comment = GitHubClassSetting.Ask },
            new GitHubModelCaps(GitHubAccess.Read, GitHubAccess.Write));

        GitHubAccessBody body = GitHubAccessBodies.BodyOf(policy, "explained");
        GitHubAccessPolicy back = GitHubAccessBodies.PolicyOf(body);

        Assert.Equal(policy.Default, back.Default);
        Assert.Equal(policy.DefaultClasses, back.DefaultClasses);
        Assert.Equal(policy.Caps, back.Caps);
        Assert.Equal(policy.Rules, back.Rules);
        Assert.Equal("explained", body.Explanation);
        Assert.Equal(new GitHubCapsBody("read", "write"), body.Caps);
        Assert.Equal(["comment", "pullRequest", "push", "merge", "workflows", "pushDefault", "forcePush"], body.DefaultClasses!.Keys, StringComparer.Ordinal);
        Assert.Equal("ask", body.DefaultClasses["comment"]);
        Assert.Equal(("allowed", "ask"), (body.Rules[0].Classes!["merge"], body.Rules[0].Classes!["forcePush"]));
        Assert.Null(body.Rules[1].Classes);

        GitHubAccessBody plain = GitHubAccessBodies.BodyOf(GitHubAccessPolicy.Initial);
        Assert.Null(plain.DefaultClasses);
        Assert.Null(plain.Caps);
        Assert.Null(plain.Explanation);
        Assert.Equal(GitHubAccessPolicy.Initial.Default, GitHubAccessBodies.PolicyOf(plain).Default);
        Assert.Null(GitHubAccessBodies.PolicyOf(plain).Caps);
    }

    [Fact]
    public void Class_words_not_named_keep_their_defaults_and_read_in_any_case()
    {
        GitHubClasses? classes = GitHubAccessBodies.ClassesOf(new Dictionary<string, string>(StringComparer.Ordinal) { ["PULLREQUEST"] = "Off", ["merge"] = "ALLOWED" });

        Assert.Equal(GitHubClasses.Defaults with { PullRequest = GitHubClassSetting.Off, Merge = GitHubClassSetting.Allowed }, classes);
        Assert.Null(GitHubAccessBodies.ClassesOf(null));
        Assert.Equal(GitHubClasses.Defaults, GitHubAccessBodies.ClassesOf(new Dictionary<string, string>(StringComparer.Ordinal)));
        Assert.Null(GitHubAccessBodies.WordsOf(null));
    }

    [Theory]
    [InlineData("pull_request", "allowed", "'pull_request' is not a kind of GitHub write: write comment, pullRequest, push, merge, workflows, pushDefault, forcePush. Nothing was changed.")]
    [InlineData("read", "allowed", "'read' is not a kind of GitHub write: write comment, pullRequest, push, merge, workflows, pushDefault, forcePush. Nothing was changed.")]
    [InlineData("merge", "sometimes", "'sometimes' is not a setting: write allowed, ask or off. Nothing was changed.")]
    [InlineData("merge", "", "'' is not a setting: write allowed, ask or off. Nothing was changed.")]
    public void A_class_word_or_setting_that_names_nothing_is_refused_and_nothing_changes(string key, string value, string expected)
    {
        var words = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value };

        Ag1Exception direct = Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.ClassesOf(words));
        Ag1Exception inDefault = Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.PolicyOf(new GitHubAccessBody("write", [], DefaultClasses: words)));
        Ag1Exception inRule = Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.PolicyOf(new GitHubAccessBody("write", [new GitHubAccessRuleBody("acme/site", "*", "write", words)])));

        Assert.All([direct, inDefault, inRule], refused =>
        {
            Assert.Equal("AG1-GH-007", refused.Code.Value);
            Assert.Equal(expected, refused.Message);
            Assert.EndsWith(" Nothing was changed.", refused.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("all")]
    [InlineData("Write")]
    [InlineData(null)]
    public void An_access_word_that_names_nothing_is_refused_in_the_default_a_rule_and_a_cap(string? word)
    {
        Ag1Exception[] refused =
        [
            Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.PolicyOf(new GitHubAccessBody(word!, []))),
            Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.PolicyOf(new GitHubAccessBody("read", [new GitHubAccessRuleBody("acme/site", "*", word!)]))),
            Assert.Throws<Ag1Exception>(() => GitHubAccessBodies.PolicyOf(new GitHubAccessBody("read", [], Caps: new GitHubCapsBody("read", word!)))),
        ];

        Assert.All(refused, static one =>
        {
            Assert.Equal(ErrorCodes.GitHubAccessInvalid, one.Code);
            Assert.EndsWith("is not an access: write none, read or write. Nothing was changed.", one.Message, StringComparison.Ordinal);
        });
    }

    private static (string Written, T Read) RoundTrip<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        string written = JsonSerializer.Serialize(value, info);
        T read = JsonSerializer.Deserialize(written, info)!;
        Assert.Equal(written, JsonSerializer.Serialize(read, info));
        return (written, read);
    }
}
