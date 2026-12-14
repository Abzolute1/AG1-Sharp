using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.GitHub;
using Ag1.Domain.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// The catalog's side of <c>github</c> (P7.4 contract 8; plan revision 114, design notes C13): each action takes its
/// own members, a name, a ref and a path by their rules, all checked before anything runs; the question shows the call as it will be
/// sent, a body in full.
/// </summary>
public sealed class GitHubSpecTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    private static readonly ToolHostEnvironment Environment = new([ContainmentTier.ReadOnly], []);

    [Theory]
    [InlineData("{\"action\":\"repo_view\",\"owner\":\"octo\",\"repo\":\"hello\"}")]
    [InlineData("{\"action\":\"issue_list\",\"owner\":\"octo\",\"repo\":\"hello\",\"state\":\"all\",\"page\":2,\"per_page\":100}")]
    [InlineData("{\"action\":\"pr_list\",\"owner\":\"octo-org\",\"repo\":\"hello.world_2\"}")]
    [InlineData("{\"action\":\"issue_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}")]
    [InlineData("{\"action\":\"pr_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}")]
    [InlineData("{\"action\":\"pr_diff\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"feature/one\"}")]
    [InlineData("{\"action\":\"file_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"path\":\"src/a b.cs\",\"ref\":\"v1.2\"}")]
    [InlineData("{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"Thanks!\"}")]
    [InlineData("{\"action\":\"pr_create\",\"owner\":\"octo\",\"repo\":\"hello\",\"title\":\"Fix\",\"head\":\"me:fix\",\"base\":\"main\"}")]
    [InlineData("""{"action":"repo_view"}""")]
    [InlineData("""{"action":"issue_search","q":"is:open crash","per_page":5}""")]
    [InlineData("""{"action":"issue_create","title":"Crash","labels":["bug"],"assignees":["mona-lisa"]}""")]
    [InlineData("""{"action":"issue_edit","number":3,"state":"closed"}""")]
    [InlineData("""{"action":"pr_create","title":"Fix","head":"fix","base":"main","draft":false}""")]
    [InlineData("""{"action":"pr_update","number":3,"body":"More"}""")]
    [InlineData("""{"action":"pr_ready","number":3}""")]
    [InlineData("""{"action":"pr_files","number":3,"page":2}""")]
    [InlineData("""{"action":"pr_reply","number":3,"comment_id":77,"body":"Fixed"}""")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":["mona"]}""")]
    [InlineData("""{"action":"pr_close","number":3}""")]
    [InlineData("""{"action":"pr_reopen","number":3}""")]
    [InlineData("""{"action":"pr_merge","number":3,"merge_method":"squash"}""")]
    [InlineData("""{"action":"checks_view","number":3}""")]
    [InlineData("""{"action":"checks_wait","ref":"main","timeout":120}""")]
    [InlineData("""{"action":"run_view","run_id":9}""")]
    [InlineData("""{"action":"job_log","job_id":9}""")]
    [InlineData("""{"action":"run_rerun","run_id":9}""")]
    public void A_call_each_action_can_make_is_prepared_with_its_action_open_to_rules(string arguments)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.True(Catalog.TryPrepare("github", given.RootElement, out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);

        Assert.Equal("action", Assert.Single(call.RuleArguments).Key);
        Assert.Equal(GitHubActions.Find(given.RootElement.GetProperty("action").GetString())!.Git ? ["https://github.com"] : ["https://api.github.com"], call.Origins);
    }

    [Theory]
    [InlineData("{\"action\":\"issue_view\",\"owner\":\"octo\",\"repo\":\"hello\"}", "$/number: issue_view needs number")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\"}", "$/ref: checks_view takes a ref or a pull request's number")]
    [InlineData("{\"action\":\"file_view\",\"owner\":\"octo\",\"repo\":\"hello\"}", "$/path: file_view needs path")]
    [InlineData("{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}", "$/body: issue_comment needs body")]
    [InlineData("{\"action\":\"pr_create\",\"owner\":\"octo\",\"repo\":\"hello\",\"head\":\"fix\",\"base\":\"main\"}", "$/title: pr_create needs title")]
    [InlineData("{\"action\":\"repo_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}", "$/number: repo_view takes no number")]
    [InlineData("{\"action\":\"issue_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"x\"}", "$/body: issue_view takes no body")]
    [InlineData("{\"action\":\"repo_view\",\"owner\":\"..\",\"repo\":\"hello\"}", "$/owner")]
    [InlineData("{\"action\":\"repo_view\",\"owner\":\"octo\",\"repo\":\"a/b\"}", "$/repo")]
    [InlineData("{\"action\":\"repo_view\",\"owner\":\"oc to\",\"repo\":\"hello\"}", "$/owner")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"main..dev\"}", "$/ref")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"-x\"}", "$/ref")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"a b\"}", "$/ref")]
    [InlineData("{\"action\":\"checks_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"ref\":\"HEAD@{1}\"}", "$/ref")]
    [InlineData("{\"action\":\"file_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"path\":\"../secret\"}", "$/path")]
    [InlineData("{\"action\":\"file_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"path\":\"/etc/passwd\"}", "$/path")]
    [InlineData("{\"action\":\"file_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"path\":\"a\\\\b\"}", "$/path")]
    [InlineData("{\"action\":\"pr_create\",\"owner\":\"octo\",\"repo\":\"hello\",\"title\":\"Fix\",\"head\":\"a b:fix\",\"base\":\"main\"}", "$/head")]
    [InlineData("{\"action\":\"pr_create\",\"owner\":\"octo\",\"repo\":\"hello\",\"title\":\"Fix\",\"head\":\"fix\",\"base\":\"ma:in\"}", "$/base")]
    [InlineData("{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"  \"}", "$/body")]
    [InlineData("{\"action\":\"repo_delete\",\"owner\":\"octo\",\"repo\":\"hello\"}", "action")]
    [InlineData("""{"action":"repo_view","owner":"octo"}""", "$/repo: give owner and repo together")]
    [InlineData("""{"action":"checks_view","ref":"main","number":3}""", "$/ref: checks_view takes a ref or")]
    [InlineData("""{"action":"pr_approve","number":3}""", "action")]
    [InlineData("""{"action":"run_dispatch","run_id":3}""", "action")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":["a b"]}""", "$/reviewers")]
    [InlineData("""{"action":"push","branch":"a..b"}""", "$/branch")]
    [InlineData("""{"action":"push","refspec":"+main:main"}""", "refspec")]
    [InlineData("""{"action":"pr_reply","number":3,"comment_id":7,"body":" "}""", "$/body")]
    [InlineData("""{"action":"checks_wait","ref":"main","timeout":5}""", "timeout")]
    public void A_call_an_action_cannot_make_is_refused_before_it_runs(string arguments, string problem)
    {
        using JsonDocument given = JsonDocument.Parse(arguments);

        Assert.False(Catalog.TryPrepare("github", given.RootElement, out _, out ToolFailure? failure));

        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"action":"issue_view","number":0}""", "$/number")]
    [InlineData("""{"action":"issue_view","number":2147483648}""", "$/number")]
    [InlineData("""{"action":"issue_list","page":0}""", "$/page")]
    [InlineData("""{"action":"issue_list","per_page":101}""", "$/per_page")]
    [InlineData("""{"action":"pr_reply","number":3,"comment_id":0,"body":"Fixed"}""", "$/comment_id")]
    [InlineData("""{"action":"run_view","run_id":0}""", "$/run_id")]
    [InlineData("""{"action":"job_log","job_id":-1}""", "$/job_id")]
    [InlineData("""{"action":"checks_wait","ref":"main","timeout":601}""", "$/timeout")]
    [InlineData("""{"action":"issue_create","title":""}""", "$/title")]
    [InlineData("""{"action":"issue_create","title":"x257"}""", "$/title")]
    [InlineData("""{"action":"issue_search","q":""}""", "$/q")]
    [InlineData("""{"action":"issue_search","q":"x257"}""", "$/q")]
    [InlineData("""{"action":"issue_create","title":"T","body":"x65537"}""", "$/body")]
    [InlineData("""{"action":"pr_create","title":"T","head":"me:x253","base":"main"}""", "$/head")]
    [InlineData("""{"action":"issue_create","title":"T","labels":items21}""", "$/labels")]
    [InlineData("""{"action":"issue_create","title":"T","labels":[""]}""", "$/labels")]
    [InlineData("""{"action":"issue_create","title":"T","labels":["x51"]}""", "$/labels")]
    [InlineData("""{"action":"issue_create","title":"T","assignees":items11}""", "$/assignees")]
    [InlineData("""{"action":"issue_create","title":"T","assignees":["x40"]}""", "$/assignees")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":[]}""", "$/reviewers")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":items11}""", "$/reviewers")]
    [InlineData("""{"action":"repo_view","owner":"x101","repo":"hello"}""", "$/owner")]
    [InlineData("""{"action":"repo_view","owner":"octo","repo":""}""", "$/repo")]
    [InlineData("""{"action":"file_view","path":"x1025"}""", "$/path")]
    [InlineData("""{"action":"push","branch":"x256"}""", "$/branch")]
    [InlineData("""{"action":"pr_create","title":"T","head":"fix","base":""}""", "$/base")]
    public void A_value_past_the_bounds_GitHub_sets_is_refused_before_it_runs(string arguments, string problem)
    {
        using JsonDocument given = JsonDocument.Parse(Expand(arguments));

        Assert.False(Catalog.TryPrepare("github", given.RootElement, out _, out ToolFailure? failure));

        Assert.StartsWith(problem + ":", failure.Message[(failure.Message.IndexOf("$/", StringComparison.Ordinal))..], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"action":"issue_view","number":2147483647}""")]
    [InlineData("""{"action":"issue_list","page":100,"per_page":1}""")]
    [InlineData("""{"action":"checks_wait","ref":"main","timeout":10}""")]
    [InlineData("""{"action":"checks_wait","number":1,"timeout":600}""")]
    [InlineData("""{"action":"issue_create","title":"x256","body":"x65536","labels":items20,"assignees":items10}""")]
    [InlineData("""{"action":"issue_create","title":"T","body":"","labels":["x50"],"assignees":["x39"]}""")]
    [InlineData("""{"action":"issue_search","q":"x256"}""")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":items10}""")]
    [InlineData("""{"action":"pr_create","title":"T","head":"me:x252","base":"main"}""")]
    [InlineData("""{"action":"repo_view","owner":"x100","repo":"x100"}""")]
    public void A_value_at_the_bounds_GitHub_sets_is_prepared(string arguments)
    {
        using JsonDocument given = JsonDocument.Parse(Expand(arguments));

        Assert.True(Catalog.TryPrepare("github", given.RootElement, out _, out ToolFailure? failure), failure?.Message);
    }

    // xN becomes N letters x; itemsN a list of N short names.
    private static string Expand(string arguments)
    {
        var built = new StringBuilder();
        for (int at = 0; at < arguments.Length;)
        {
            int prefix = arguments.AsSpan(at).StartsWith("items", StringComparison.Ordinal) ? 5 : arguments[at] == 'x' ? 1 : 0;
            int end = at + prefix;
            while (prefix > 0 && end < arguments.Length && char.IsAsciiDigit(arguments[end]))
            {
                end++;
            }

            if (prefix == 0 || end == at + prefix)
            {
                built.Append(arguments[at]);
                at++;
                continue;
            }

            int count = int.Parse(arguments.AsSpan(at + prefix, end - at - prefix), CultureInfo.InvariantCulture);
            built.Append(prefix == 1 ? new string('x', count) : "[" + string.Join(",", Enumerable.Range(1, count).Select(static item => "\"a" + item.ToString(CultureInfo.InvariantCulture) + "\"")) + "]");
            at = end;
        }

        return built.ToString();
    }

    [Fact]
    public void A_writes_question_shows_the_repository_the_target_and_the_body_in_full()
    {
        string body = "Line one.\n\n" + new string('x', 20_000) + "\nThe end.";
        using JsonDocument given = JsonDocument.Parse("{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"" + JsonEncodedText.Encode(body).Value + "\"}");
        Assert.True(Catalog.TryPrepare("github", given.RootElement, out PreparedToolCall? call, out _));

        Assert.Equal(
            [("Action", "issue_comment"), ("Repository", "octo/hello"), ("Number", "7"), ("Body", body)],
            Catalog.Describe(call, Environment, preview: null).Select(static field => (field.Label, field.Value)));
    }

    [Fact]
    public void A_pull_requests_question_shows_its_title_branches_and_description()
    {
        using JsonDocument given = JsonDocument.Parse("{\"action\":\"pr_create\",\"owner\":\"octo\",\"repo\":\"hello\",\"title\":\"Fix it\",\"head\":\"me:fix\",\"base\":\"main\",\"body\":\"Why.\"}");
        Assert.True(Catalog.TryPrepare("github", given.RootElement, out PreparedToolCall? call, out _));

        Assert.Equal(
            [("Action", "pr_create"), ("Repository", "octo/hello"), ("Title", "Fix it"), ("Head", "me:fix"), ("Base", "main"), ("Body", "Why.")],
            Catalog.Describe(call, Environment, preview: null).Select(static field => (field.Label, field.Value)));
    }

    [Fact]
    public void Each_action_of_the_table_is_named_to_the_model_and_in_the_refusal_of_any_other_and_writes_only_when_its_class_is_not_a_read()
    {
        ToolCatalogEntry entry = Catalog.Entries.Single(static entry => entry.Name is "github");
        string[] listed = [.. GitHubActions.All.Select(static action => action.Name)];
        using JsonDocument unknown = JsonDocument.Parse("""{"action":"repo_delete"}""");
        Assert.False(Catalog.TryPrepare("github", unknown.RootElement, out _, out ToolFailure? failure));

        // The schema names them as an enum again (row D-P8-69), so its own refusal lists them, in order of their names.
        Assert.Equal(listed, entry.InputSchema.GetProperty("properties").GetProperty("action").GetProperty("enum").EnumerateArray().Select(static name => name.GetString()!), StringComparer.Ordinal);
        Assert.EndsWith("$/action: expected one of " + string.Join(", ", listed.Order(StringComparer.Ordinal)) + ".", failure.Message, StringComparison.Ordinal);
        foreach (GitHubActions.Action action in GitHubActions.All)
        {
            Assert.Matches("(^|[ ;,:.(])" + action.Name + "[ ;,.]", entry.Description);
            Assert.Equal(action.Class != GitHubActionClass.Read, GitHubSpec.IsWrite(action.Name));
        }

        Assert.DoesNotContain(listed, static name => name.Contains("approve", StringComparison.Ordinal) || name.Contains("dispatch", StringComparison.Ordinal) || name.Contains("delete", StringComparison.Ordinal));
        Assert.False(GitHubSpec.IsWrite(null));
    }

    [Fact]
    public void Git_actions_reach_github_com_and_the_rest_the_api()
    {
        using JsonDocument push = JsonDocument.Parse("""{"action":"push"}""");
        using JsonDocument read = JsonDocument.Parse("""{"action":"repo_view"}""");
        Assert.True(Catalog.TryPrepare("github", push.RootElement, out PreparedToolCall? pushed, out _));
        Assert.True(Catalog.TryPrepare("github", read.RootElement, out PreparedToolCall? viewed, out _));

        Assert.Equal(["https://github.com"], pushed.Origins);
        Assert.Equal(["https://api.github.com"], viewed.Origins);
    }
}
