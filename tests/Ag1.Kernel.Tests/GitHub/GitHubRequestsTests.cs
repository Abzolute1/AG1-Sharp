using System.Text;
using System.Text.Json;
using Ag1.Domain.GitHub;
using Ag1.Kernel.GitHub;

namespace Ag1.Kernel.Tests.GitHub;

/// <summary>
/// The REST request of every action of the <c>github</c> tool made of one request (GitHub stage 2): its method, its path with every segment
/// encoded, its media type, its body, and the class the owner's table decides it by, which is the class of the action.
/// </summary>
public sealed class GitHubRequestsTests
{
    private const string Repository = "octo/hello";

    [Theory]
    [InlineData("""{"action":"repo_view"}""", "GET", "/repos/octo/hello", GitHubRequest.Json, null)]
    [InlineData("""{"action":"issue_list","state":"closed","per_page":5,"page":3}""", "GET", "/repos/octo/hello/issues?state=closed&per_page=5&page=3", GitHubRequest.Json, null)]
    [InlineData("""{"action":"pr_list"}""", "GET", "/repos/octo/hello/pulls", GitHubRequest.Json, null)]
    [InlineData("""{"action":"issue_view","number":7}""", "GET", "/repos/octo/hello/issues/7", GitHubRequest.Json, null)]
    [InlineData("""{"action":"issue_search","q":"is:open label:bug","per_page":10}""", "GET", "/search/issues?q=repo%3Aocto%2Fhello%20is%3Aopen%20label%3Abug&per_page=10", GitHubRequest.Json, null)]
    [InlineData("""{"action":"pr_files","number":8,"page":2}""", "GET", "/repos/octo/hello/pulls/8/files?page=2", GitHubRequest.Json, null)]
    [InlineData("""{"action":"pr_diff","number":8}""", "GET", "/repos/octo/hello/pulls/8", GitHubRequest.Diff, null)]
    [InlineData("""{"action":"file_view","path":"src/a b#.cs","ref":"v1&2"}""", "GET", "/repos/octo/hello/contents/src/a%20b%23.cs?ref=v1%262", GitHubRequest.Raw, null)]
    [InlineData("""{"action":"issue_create","title":"Crash","body":"Steps","labels":["bug"],"assignees":["mona"]}""", "POST", "/repos/octo/hello/issues", GitHubRequest.Json, """{"title":"Crash","body":"Steps","labels":["bug"],"assignees":["mona"]}""")]
    [InlineData("""{"action":"issue_edit","number":7,"labels":["bug","p1"],"state":"closed"}""", "PATCH", "/repos/octo/hello/issues/7", GitHubRequest.Json, """{"labels":["bug","p1"],"state":"closed"}""")]
    [InlineData("""{"action":"issue_comment","number":7,"body":"Thanks"}""", "POST", "/repos/octo/hello/issues/7/comments", GitHubRequest.Json, """{"body":"Thanks"}""")]
    [InlineData("""{"action":"pr_create","title":"Fix","head":"me:fix","base":"main"}""", "POST", "/repos/octo/hello/pulls", GitHubRequest.Json, """{"title":"Fix","head":"me:fix","base":"main","draft":true}""")]
    [InlineData("""{"action":"pr_create","title":"Fix","head":"fix","base":"main","body":"Why","draft":false}""", "POST", "/repos/octo/hello/pulls", GitHubRequest.Json, """{"title":"Fix","head":"fix","base":"main","body":"Why","draft":false}""")]
    [InlineData("""{"action":"pr_update","number":8,"title":"Better"}""", "PATCH", "/repos/octo/hello/pulls/8", GitHubRequest.Json, """{"title":"Better"}""")]
    [InlineData("""{"action":"pr_reply","number":8,"comment_id":99,"body":"Done"}""", "POST", "/repos/octo/hello/pulls/8/comments/99/replies", GitHubRequest.Json, """{"body":"Done"}""")]
    [InlineData("""{"action":"pr_reviewers","number":8,"reviewers":["mona","hubot"]}""", "POST", "/repos/octo/hello/pulls/8/requested_reviewers", GitHubRequest.Json, """{"reviewers":["mona","hubot"]}""")]
    [InlineData("""{"action":"pr_close","number":8}""", "PATCH", "/repos/octo/hello/pulls/8", GitHubRequest.Json, """{"state":"closed"}""")]
    [InlineData("""{"action":"pr_reopen","number":8}""", "PATCH", "/repos/octo/hello/pulls/8", GitHubRequest.Json, """{"state":"open"}""")]
    [InlineData("""{"action":"pr_merge","number":8,"merge_method":"squash"}""", "PUT", "/repos/octo/hello/pulls/8/merge", GitHubRequest.Json, """{"merge_method":"squash"}""")]
    [InlineData("""{"action":"run_rerun","run_id":42}""", "POST", "/repos/octo/hello/actions/runs/42/rerun-failed-jobs", GitHubRequest.Json, "{}")]
    public void Each_action_makes_its_request_under_its_class(string arguments, string method, string path, string accept, string? body)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);
        string action = document.RootElement.GetProperty("action").GetString()!;

        GitHubRequest request = GitHubRequests.Build(action, document.RootElement, Repository);

        Assert.Equal((method, path, accept), (request.Method, request.PathAndQuery, request.Accept));
        Assert.Equal(body, request.Body is { } sent ? Encoding.UTF8.GetString(sent.Span) : null);
        Assert.Equal(request.Writes ? GitHubActions.ClassOf(action) : GitHubActionClass.Read, request.Class);
        Assert.Equal(request.Writes, request.Class != GitHubActionClass.Read);
    }

    [Fact]
    public void A_search_is_held_to_the_one_repository_it_names()
    {
        using JsonDocument document = JsonDocument.Parse("""{"action":"issue_search","q":"repo:other/secret is:open"}""");

        GitHubRequest request = GitHubRequests.Build("issue_search", document.RootElement, Repository);

        Assert.Equal(Repository, request.Repository);
        Assert.StartsWith("/search/issues?q=" + Uri.EscapeDataString("repo:octo/hello "), request.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public void Marking_ready_is_the_one_fixed_mutation_with_the_node_id_as_its_only_variable()
    {
        GitHubRequest request = GitHubRequests.Ready(Repository, "PR_kwDOAB", "8");

        Assert.Equal(("POST", "/graphql", GitHubActionClass.PullRequest, Repository), (request.Method, request.PathAndQuery, request.Class, request.Repository));
        using JsonDocument body = JsonDocument.Parse(request.Body!.Value);
        Assert.Equal(GitHubRequest.ReadyMutation, body.RootElement.GetProperty("query").GetString());
        Assert.Equal("PR_kwDOAB", body.RootElement.GetProperty("variables").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("""{"action":"pr_create","title":"T","head":"a","base":"main"}""", "open a draft pull request from a into main")]
    [InlineData("""{"action":"pr_create","title":"T","head":"a","base":"main","draft":false}""", "open a pull request from a into main")]
    [InlineData("""{"action":"issue_edit","number":3,"state":"closed"}""", "close issue #3")]
    [InlineData("""{"action":"pr_merge","number":3}""", "merge pull request #3 (merge)")]
    [InlineData("""{"action":"pr_reviewers","number":3,"reviewers":["mona"]}""", "ask @mona to review #3")]
    [InlineData("""{"action":"run_rerun","run_id":5}""", "re-run the failed jobs of workflow run 5")]
    [InlineData("""{"action":"push","force":true}""", "push the current branch, forced if it must be")]
    public void A_write_says_what_it_does(string arguments, string what)
    {
        using JsonDocument document = JsonDocument.Parse(arguments);

        Assert.Equal(what, GitHubRequests.WhatOf(document.RootElement.GetProperty("action").GetString()!, document.RootElement));
    }
}
