using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Kernel.GitHub;
using Ag1.Kernel.Tests.Support;

namespace Ag1.Kernel.Tests.GitHub;

/// <summary>
/// What the model reads of GitHub's answers, and the requests the arguments make (plan revision 114, design notes
/// C13): each action's members without the API's links, a pull request marked in the issue list, a diff and a file as they came, a
/// binary one not shown, and every path segment encoded.
/// </summary>
public sealed class GitHubTextTests
{
    [Fact]
    public void A_repository_is_its_name_kind_description_branch_and_counts()
    {
        string text = GitHubText.Of("repo_view", Json("{\"full_name\":\"octo/hello\",\"visibility\":\"public\",\"archived\":true,\"fork\":false,\"description\":\"Says\\nhello.\",\"default_branch\":\"main\",\"stargazers_count\":5,\"forks_count\":1,\"open_issues_count\":3,\"language\":\"C#\",\"html_url\":\"https://github.com/octo/hello\",\"owner\":{\"url\":\"https://api.github.com/users/octo\"}}"));

        Assert.Equal("octo/hello (public, archived)\nSays hello.\ndefault branch main; 5 stars; 1 forks; 3 open issues and pull requests; C#\nhttps://github.com/octo/hello\n", text);
    }

    [Fact]
    public void The_issue_list_marks_the_pull_requests_it_holds_and_an_empty_one_says_so()
    {
        string text = GitHubText.Of("issue_list", Json("[{\"number\":1,\"title\":\"Bug\",\"state\":\"open\",\"user\":{\"login\":\"mona\"},\"labels\":[],\"comments\":0},{\"number\":2,\"title\":\"Fix\",\"state\":\"closed\",\"user\":{\"login\":\"hubot\"},\"labels\":[{\"name\":\"a\"},{\"name\":\"b\"}],\"comments\":4,\"pull_request\":{\"url\":\"x\"}}]"));

        Assert.Equal("#1 [open] Bug — @mona (0 comments)\n#2 [closed] Fix — @hubot {a, b} (4 comments) [pull request]\n", text);
        Assert.Equal("No issues.\n", GitHubText.Of("issue_list", Json("[]")));
    }

    [Fact]
    public void A_pull_request_is_its_line_its_state_its_changes_and_its_description()
    {
        string text = GitHubText.Of("pr_view", Json("{\"number\":8,\"title\":\"Fix it\",\"state\":\"open\",\"draft\":true,\"user\":{\"login\":\"mona\"},\"head\":{\"label\":\"mona:fix\"},\"base\":{\"label\":\"octo:main\"},\"merged\":false,\"mergeable\":null,\"commits\":2,\"additions\":10,\"deletions\":3,\"changed_files\":1,\"html_url\":\"https://github.com/octo/hello/pull/8\",\"body\":null}"));

        Assert.Equal("#8 [open, draft] Fix it — @mona (mona:fix → octo:main)\nnot merged; mergeability not known yet; 2 commits, +10 −3 in 1 files\nhttps://github.com/octo/hello/pull/8\n\n(no description)\n", text);
    }

    [Fact]
    public void Check_runs_are_named_with_their_status_and_conclusion()
    {
        string text = GitHubText.Of("checks_view", Json("{\"total_count\":2,\"check_runs\":[{\"name\":\"build\",\"status\":\"completed\",\"conclusion\":\"success\"},{\"name\":\"test\",\"status\":\"in_progress\",\"conclusion\":null}]}"));

        Assert.Equal("2 check runs\n- build: completed, success\n- test: in_progress, none yet\n", text);
    }

    [Fact]
    public void A_file_is_its_text_a_binary_one_is_not_shown_and_a_directory_is_listed()
    {
        Assert.Equal("line 1\nline 2\n", GitHubText.Of("file_view", Raw("line 1\nline 2\n")));
        Assert.Equal("A binary file of 4 bytes; not shown.\n", GitHubText.Of("file_view", new GitHubResponse(200, null, new byte[] { 0x89, 0x50, 0, 1 }, Truncated: false)));
        Assert.Equal("A directory:\n- src (dir)\n- README.md (file)\n", GitHubText.Of("file_view", Json(" [{\"name\":\"src\",\"type\":\"dir\"},{\"name\":\"README.md\",\"type\":\"file\"}]")));
    }

    [Fact]
    public void A_long_answer_is_cut_at_a_lines_end_and_says_how_much_was_left_out()
    {
        string diff = string.Concat(Enumerable.Repeat("+" + new string('d', 30) + "\n", 4_000));

        string text = GitHubText.Of("pr_diff", Raw(diff));

        Assert.True(text.Length < GitHubText.MaxChars + 200, text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string kept = text[..text.IndexOf('[', StringComparison.Ordinal)];
        Assert.EndsWith("\n", kept, StringComparison.Ordinal);
        Assert.StartsWith(kept, diff, StringComparison.Ordinal);
        Assert.Contains($"[{diff.Length - kept.Length} more characters not shown", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_answer_gives_githubs_message_on_one_line_and_a_json_answer_that_is_not_the_actions_is_malformed()
    {
        (string text, ToolException? failure) = GitHubCalls.Answer("issue_view", new GitHubResponse(422, null, Encoding.UTF8.GetBytes("{\"message\":\"Validation\\nFailed\",\"errors\":[]}"), Truncated: false));
        (string unreadable, ToolException? malformed) = GitHubCalls.Answer("issue_list", Json("{\"not\":\"a list\"}"));
        (_, ToolException? cut) = GitHubCalls.Answer("issue_list", new GitHubResponse(200, null, Encoding.UTF8.GetBytes("[{\"num"), Truncated: true));

        Assert.Equal(("GitHub answered 422: Validation Failed", ErrorCodes.GitHubStatus), (text, failure!.Code));
        Assert.Equal(("GitHub's answer is not the JSON this action returns.", ErrorCodes.GitHubMalformed), (unreadable, malformed!.Code));
        Assert.Contains("was cut", cut!.Message, StringComparison.Ordinal);
    }

    private static GitHubResponse Json(string body) => ScriptedGitHub.Json(200, body);

    private static GitHubResponse Raw(string body) => new(200, "application/vnd.github.raw+json", Encoding.UTF8.GetBytes(body), Truncated: false);
}
