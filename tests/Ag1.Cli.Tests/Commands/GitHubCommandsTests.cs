using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s github status|disconnect|access|activity</c> against a canned Host (2026-12-03): the status says how GitHub is connected, what
/// AG1 Sharp may do there, whether the sign-in renews, where the app is installed and where to change it; the access table shows the
/// default, each kind of write, the caps and the rules, and a change sends the whole table back with only what it names changed; the
/// record of what models did is listed newest first and is cleared only with <c>--yes</c>.
/// </summary>
public sealed class GitHubCommandsTests
{
    private const string Explanation = "The rule that names a request most exactly decides it.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connected_status_says_how_what_until_when_where_it_is_installed_and_what_to_change()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.Status, new GitHubStatusBody(
            true,
            "Connected as octocat",
            [],
            [],
            Login: "octocat",
            Way: GitHubWays.Device,
            TokenKind: "GitHub app user token",
            ExpiresAt: "2027-06-01T00:00:00Z",
            Problem: "acme has not given the app its new repositories yet.",
            WayWords: "AG1 Sharp's GitHub app",
            Permissions: "read code, issues and pull requests; write issues and pull requests",
            Renews: true,
            Installations: [new GitHubInstallationBody(1, "octocat", false, false, "Your account: 4 repositories", "https://github.com/settings/installations/1", 4), new GitHubInstallationBody(2, "acme", true, true, "acme: all repositories", "https://github.com/organizations/acme/settings/installations/2")],
            Links: [new GitHubLinkBody("Install the app on another account", "https://github.com/apps/ag1-sharp/installations/new")]));

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, "github", "status", "--check");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(
            "Connected as octocat\n"
            + "  Connected with AG1 Sharp's GitHub app\n"
            + "  GitHub app user token\n"
            + "  What AG1 Sharp may do on GitHub: read code, issues and pull requests; write issues and pull requests\n"
            + "  The sign-in renews by itself until 2027-06-01T00:00:00Z\n"
            + "  AG1 Sharp's GitHub app is installed on:\n"
            + "    Your account: 4 repositories. Change which repositories: https://github.com/settings/installations/1\n"
            + "    acme: all repositories. Change which repositories: https://github.com/organizations/acme/settings/installations/2\n"
            + "  acme has not given the app its new repositories yet.\n"
            + "  Install the app on another account: https://github.com/apps/ag1-sharp/installations/new\n",
            terminal.Output);
        Assert.True(Assert.Single(host.Bodies<GitHubStatusRequestBody>(GitHubMethods.Status)).Check);
    }

    [Fact]
    public async Task A_token_that_does_not_renew_says_when_it_expires_and_a_disconnect_says_what_is_left_on_github()
    {
        const string Next = "The app stays installed on your account; remove it on GitHub if you no longer want it.";
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.Status, new GitHubStatusBody(true, "Connected as octocat", ["repo"], [], TokenKind: "OAuth token (GitHub CLI)", ExpiresAt: "2027-01-01T00:00:00Z", WayWords: "the GitHub CLI"));
        host.Answer(GitHubMethods.Disconnect, new GitHubStatusBody(false, "Not connected", [], [new GitHubWayBody(GitHubWays.Cli, "Sign in with the GitHub CLI", true, "Opens GitHub in your browser.")], Links: [new GitHubLinkBody("Remove the app", "https://github.com/settings/installations")], Next: Next));

        (int shown, ScriptedTerminal status) = await AgAsync(host, "github", "status");
        (int gone, ScriptedTerminal disconnect) = await AgAsync(host, "github", "disconnect");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (shown, gone));
        Assert.Equal("Connected as octocat\n  Connected with the GitHub CLI\n  OAuth token (GitHub CLI); scopes: repo\n  Expires 2027-01-01T00:00:00Z\n", status.Output);
        Assert.Equal(
            "Disconnected. AG1 Sharp no longer holds a GitHub token; the GitHub CLI and your other apps stay signed in.\n" + Next + "\n  Remove the app: https://github.com/settings/installations\n",
            disconnect.Output);
    }

    [Fact]
    public async Task A_status_after_a_disconnect_says_what_is_left_and_how_to_connect_again()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.Status, new GitHubStatusBody(false, "Not connected", [], [new GitHubWayBody(GitHubWays.Device, "Sign in on GitHub", true, "Opens GitHub with a one-time code.")], Next: "The app is still installed on acme."));

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, "github", "status");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("Not connected\n  The app is still installed on acme.\n  Sign in on GitHub: Opens GitHub with a one-time code.\n", terminal.Output);
    }

    [Fact]
    public async Task The_access_table_shows_the_default_each_kind_of_write_the_caps_and_the_rules()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.AccessRead, Table());

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, "github", "access");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(
            "Every repository, every model: read and write\n"
            + "  acme/site, local models: read and write\n"
            + "  octo/*, every model: read only\n"
            + "Kinds of write under read and write (change one with --class kind=setting):\n"
            + "  every repository, every model: comment=ask, pullRequest=allowed, push=allowed, merge=ask, workflows=ask, pushDefault=off, forcePush=off\n"
            + "  acme/site, local models: comment=allowed, pullRequest=allowed, push=allowed, merge=allowed, workflows=ask, pushDefault=off, forcePush=off\n"
            + "Never more than this, whatever a rule says: models on this PC read only; cloud models read and write (no cap).\n"
            + Explanation + "\n",
            terminal.Output);
    }

    [Fact]
    public async Task A_table_without_caps_or_classes_shows_the_defaults_and_no_cap()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.AccessRead, new GitHubAccessBody("read", []));

        (_, ScriptedTerminal terminal) = await AgAsync(host, "github", "access");

        Assert.Equal(
            "Every repository, every model: read only\n"
            + "Kinds of write under read and write (change one with --class kind=setting):\n"
            + "  every repository, every model: comment=allowed, pullRequest=allowed, push=allowed, merge=ask, workflows=ask, pushDefault=off, forcePush=off\n"
            + "No cap: the rules alone decide. 'ag1s github access cap local read' would keep the models on this PC to reading.\n",
            terminal.Output);
    }

    [Fact]
    public async Task Setting_a_rules_kinds_of_write_sends_the_whole_table_back_with_only_that_changed()
    {
        await using var host = new CannedHost();
        GitHubAccessBody table = Table();
        host.Answer<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, _ => table);
        host.Answer<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, sent => table = sent with { Explanation = Explanation });

        (int changed, ScriptedTerminal terminal) = await AgAsync(host, "github", "access", "set", "acme/site", "write", "--model", "local", "--class", "merge=off", "--class", "PushDefault=Ask");
        (int added, _) = await AgAsync(host, "github", "access", "set", "new/repo", "write", "--class", "workflows=allowed");
        (int plain, _) = await AgAsync(host, "github", "access", "set", "octo/*", "none");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (changed, added, plain));
        IReadOnlyList<GitHubAccessBody> sent = host.Bodies<GitHubAccessBody>(GitHubMethods.AccessSet);
        Assert.Equal(3, sent.Count);
        GitHubAccessBody first = sent[0];
        Assert.Null(first.Explanation);
        Assert.Equal(("write", new GitHubCapsBody("read", "write")), (first.Default, first.Caps));
        Assert.Equal(Table().DefaultClasses, first.DefaultClasses);
        Assert.Equal(["acme/site", "octo/*"], first.Rules.Select(static rule => rule.Repository), StringComparer.Ordinal);
        Assert.Equal(Words(("comment", "allowed"), ("pullRequest", "allowed"), ("push", "allowed"), ("merge", "off"), ("workflows", "ask"), ("pushDefault", "ask"), ("forcePush", "off")), first.Rules[0].Classes);
        Assert.Equal(Table().Rules[1], first.Rules[1]);
        Assert.Contains("  acme/site, local models: comment=allowed, pullRequest=allowed, push=allowed, merge=off, workflows=ask, pushDefault=ask, forcePush=off\n", terminal.Output, StringComparison.Ordinal);

        // A new rule starts from the defaults; a rule set again without --class keeps its classes; the rest of the table stays.
        GitHubAccessRuleBody newRule = sent[1].Rules[^1];
        Assert.Equal(("new/repo", "*", "write"), (newRule.Repository, newRule.Model, newRule.Access));
        Assert.Equal(Words(("comment", "allowed"), ("pullRequest", "allowed"), ("push", "allowed"), ("merge", "ask"), ("workflows", "allowed"), ("pushDefault", "off"), ("forcePush", "off")), newRule.Classes);
        Assert.Equal(sent[1].Rules[0].Classes, sent[2].Rules[0].Classes);
        Assert.Equal(new GitHubAccessRuleBody("octo/*", "*", "none"), sent[2].Rules[1]);
        Assert.Equal(3, sent[2].Rules.Count);
        Assert.Equal(new GitHubCapsBody("read", "write"), sent[2].Caps);
    }

    [Fact]
    public async Task The_defaults_kinds_of_write_change_without_its_level_and_its_level_without_them()
    {
        await using var host = new CannedHost();
        GitHubAccessBody table = Table();
        host.Answer<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, _ => table);
        host.Answer<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, sent => table = sent);

        (int classes, _) = await AgAsync(host, "github", "access", "default", "--class", "forcePush=ask");
        (int level, _) = await AgAsync(host, "github", "access", "default", "read");
        (int nothing, ScriptedTerminal empty) = await AgAsync(host, "github", "access", "default");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Usage), (classes, level, nothing));
        IReadOnlyList<GitHubAccessBody> sent = host.Bodies<GitHubAccessBody>(GitHubMethods.AccessSet);
        Assert.Equal(2, sent.Count);
        Assert.Equal("write", sent[0].Default);
        Assert.Equal(Words(("comment", "ask"), ("pullRequest", "allowed"), ("push", "allowed"), ("merge", "ask"), ("workflows", "ask"), ("pushDefault", "off"), ("forcePush", "ask")), sent[0].DefaultClasses);
        Assert.Equal("read", sent[1].Default);
        Assert.Equal(sent[0].DefaultClasses, sent[1].DefaultClasses);
        Assert.Equal(new GitHubCapsBody("read", "write"), sent[1].Caps);
        Assert.Contains("give the access (none, read or write), --class kind=setting, or both", Assert.Single(empty.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cap_changes_one_kind_of_model_and_keeps_the_rest()
    {
        await using var host = new CannedHost();
        GitHubAccessBody table = new("write", [new GitHubAccessRuleBody("acme/site", "*", "read")]);
        host.Answer<EmptyBody, GitHubAccessBody>(GitHubMethods.AccessRead, _ => table);
        host.Answer<GitHubAccessBody, GitHubAccessBody>(GitHubMethods.AccessSet, sent => table = sent);

        (int local, ScriptedTerminal shown) = await AgAsync(host, "github", "access", "cap", "local", "read");
        (int cloud, _) = await AgAsync(host, "github", "access", "cap", "Cloud", "NONE");
        (int lifted, _) = await AgAsync(host, "github", "access", "cap", "local", "write");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (local, cloud, lifted));
        Assert.Equal([new GitHubCapsBody("read", "write"), new GitHubCapsBody("read", "none"), new GitHubCapsBody("write", "none")], host.Bodies<GitHubAccessBody>(GitHubMethods.AccessSet).Select(static body => body.Caps));
        Assert.All(host.Bodies<GitHubAccessBody>(GitHubMethods.AccessSet), static body => Assert.Equal(new GitHubAccessRuleBody("acme/site", "*", "read"), Assert.Single(body.Rules)));
        Assert.Contains("Never more than this, whatever a rule says: models on this PC read only; cloud models read and write (no cap).\n", shown.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("'everyone' is not a kind of model: write local or cloud.", "cap", "everyone", "read")]
    [InlineData("'all' is not an access: write none, read, or write for no cap.", "cap", "local", "all")]
    [InlineData("'merge' is not kind=setting; write it as merge=ask, for example.", "set", "acme/site", "write", "--class", "merge")]
    [InlineData("'read' is not a kind of write: write comment, pullRequest, push, merge, workflows, pushDefault, forcePush.", "set", "acme/site", "write", "--class", "read=off")]
    [InlineData("'pull_request' is not a kind of write", "default", "--class", "pull_request=off")]
    [InlineData("'sometimes' is not a setting: write allowed, ask or off.", "default", "write", "--class", "merge=sometimes")]
    public async Task A_change_that_names_nothing_is_refused_before_the_host_is_asked(string said, params string[] words)
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.AccessRead, Table());

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, ["github", "access", .. words]);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains(said, Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task The_record_is_listed_newest_first_in_this_pcs_time_with_the_filters_sent()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.ActivityList, new GitHubActivityBody(
            [
                new GitHubActivityEntryBody("2026-12-03T12:01:00Z", "acme/site", "Commented on issue #12", "Done", true, "Qwen", "ses_1", 201, "https://github.com/acme/site/issues/12#issuecomment-1"),
                new GitHubActivityEntryBody("2026-12-03T11:59:30Z", "acme/site", "Merged pull request #3\nfor real", "Refused by your settings", true),
            ],
            Total: 7,
            Kept: 1000));
        var time = new FakeTimeProvider();
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus two", "plus two"));

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, time, "github", "activity", "--repository", "acme/site", "--model", "Qwen", "--limit", "2");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(new GitHubActivityListBody("acme/site", "Qwen", 2), Assert.Single(host.Bodies<GitHubActivityListBody>(GitHubMethods.ActivityList)));
        Assert.Equal(
            "2026-12-03 14:01  acme/site  Qwen  Commented on issue #12  Done  https://github.com/acme/site/issues/12#issuecomment-1\n"
            + "2026-12-03 13:59  acme/site  unknown model  Merged pull request #3 for real  Refused by your settings\n"
            + "2 of 7, newest first. The record keeps the newest 1000; only you can clear it, with 'ag1s github activity clear'.\n",
            terminal.Output);
    }

    [Fact]
    public async Task An_empty_record_says_so_and_a_limit_out_of_range_is_refused_before_the_host_is_asked()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.ActivityList, new GitHubActivityBody([], 0, 1000));

        (int all, ScriptedTerminal none) = await AgAsync(host, "github", "activity");
        (int filtered, ScriptedTerminal nothing) = await AgAsync(host, "github", "activity", "--model", "Grok");
        int before = host.Calls.Count;
        (int zero, ScriptedTerminal low) = await AgAsync(host, "github", "activity", "--limit", "0");
        (int many, _) = await AgAsync(host, "github", "activity", "--limit", "501");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Usage, ExitCodes.Usage), (all, filtered, zero, many));
        Assert.Equal(new GitHubActivityListBody(), host.Bodies<GitHubActivityListBody>(GitHubMethods.ActivityList)[0]);
        Assert.Equal("ag1s: no model has used GitHub yet, or the record was cleared.", Assert.Single(none.Errors));
        Assert.Contains("nothing in the record matches", Assert.Single(nothing.Errors), StringComparison.Ordinal);
        Assert.Equal("ag1s: --limit is from 1 to 500.", Assert.Single(low.Errors));
        Assert.Equal(before, host.Calls.Count);
        Assert.Equal(string.Empty, none.Output);
    }

    [Fact]
    public async Task Clearing_the_record_needs_yes_and_without_it_nothing_is_cleared()
    {
        await using var host = new CannedHost();
        host.Answer(GitHubMethods.ActivityClear, new GitHubActivityBody([], 0, 1000));

        (int refused, ScriptedTerminal asked) = await AgAsync(host, "github", "activity", "clear");
        Assert.Empty(host.Calls);
        (int cleared, ScriptedTerminal done) = await AgAsync(host, "github", "activity", "clear", "--yes");

        Assert.Equal((ExitCodes.Usage, ExitCodes.Success), (refused, cleared));
        Assert.Contains("cannot be undone. Nothing was cleared. To clear it: ag1s github activity clear --yes", Assert.Single(asked.Errors), StringComparison.Ordinal);
        Assert.Equal([GitHubMethods.ActivityClear], host.Calls.Select(static call => call.Method), StringComparer.Ordinal);
        Assert.Equal("Cleared the record of what models did on GitHub.\n", done.Output);
    }

    [Fact]
    public async Task The_help_names_the_record()
    {
        await using var host = new CannedHost();

        (int exit, ScriptedTerminal terminal) = await AgAsync(host, "--help");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("ag1s github activity                   What models did on GitHub, newest first.\n", terminal.Output, StringComparison.Ordinal);
    }

    /// <summary>A table with a default's class, a rule with classes, a rule without, and a cap for the models on this PC.</summary>
    private static GitHubAccessBody Table() => new(
        "write",
        [new GitHubAccessRuleBody("acme/site", "local", "write", Words(("merge", "allowed"))), new GitHubAccessRuleBody("octo/*", "*", "read")],
        Explanation,
        Words(("comment", "ask")),
        new GitHubCapsBody("read", "write"));

    private static Dictionary<string, string> Words(params (string Key, string Setting)[] words) =>
        words.ToDictionary(static pair => pair.Key, static pair => pair.Setting, StringComparer.Ordinal);

    private static Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(CannedHost host, params string[] args) => AgAsync(host, TimeProvider.System, args);

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(CannedHost host, TimeProvider time, params string[] args)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        int exit = await CliApp.RunAsync(new CliContext(terminal, host, Offline: true, "9.9.9", time), args, Ct);
        return (exit, terminal);
    }
}
