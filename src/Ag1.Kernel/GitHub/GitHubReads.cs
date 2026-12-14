using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// The actions of the <c>github</c> tool made of more than one request (GitHub stage 2), each request sent by the Host under its own class:
/// <c>pr_view</c> with the conversation, reviews and line comments; the checks of a ref or of a pull request's head, read once or waited for;
/// a workflow run with its jobs; a failed job's log; marking a pull request ready; and an issue's state changed only when it is not a pull
/// request, whose closing is a merge-class action of its own.
/// </summary>
internal sealed class GitHubReads(IGitHub gitHub, OperationId operation)
{
    /// <summary>The time <c>checks_wait</c> waits when the call gives none.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromMinutes(5);

    /// <summary>One request and its answer.</summary>
    public async Task<GitHubDone> SingleAsync(string action, GitHubRequest request, CancellationToken cancellationToken)
    {
        GitHubResponse response = await gitHub.SendAsync(operation, request, cancellationToken).ConfigureAwait(false);
        (string text, ToolException? failure) = GitHubCalls.Answer(action, response);
        return new GitHubDone(text, response.Status, failure, [(response, "github.response")]);
    }

    /// <summary><c>pr_view</c>: the pull request, then what was said on it; a part that could not be read is said so.</summary>
    public async Task<GitHubDone> PullAsync(string repository, string number, CancellationToken cancellationToken)
    {
        string pulls = GitHubRequests.Repos(repository) + "/pulls/" + number;
        GitHubResponse pull = await gitHub.SendAsync(operation, GitHubRequests.Get(pulls), cancellationToken).ConfigureAwait(false);
        if (!pull.Succeeded)
        {
            return Failed(pull);
        }

        var text = new StringBuilder(GitHubCalls.Answer("pr_view", pull).Text);
        var answers = new List<(GitHubResponse, string)> { (pull, "github.response") };
        foreach ((string path, string what, Action<StringBuilder, JsonElement> write) in new (string, string, Action<StringBuilder, JsonElement>)[]
        {
            (GitHubRequests.Repos(repository) + "/issues/" + number + "/comments?per_page=100", "the conversation", GitHubThreads.Conversation),
            (pulls + "/reviews?per_page=100", "the reviews", GitHubThreads.Reviews),
            (pulls + "/comments?per_page=100", "the line comments", GitHubThreads.LineComments),
        })
        {
            (GitHubResponse? answer, string? unread) = await TryAsync(GitHubRequests.Get(path), cancellationToken).ConfigureAwait(false);
            if (answer is not null)
            {
                answers.Add((answer, "github." + what[4..].Replace(' ', '_')));
            }

            Section(text, answer, unread, what, write);
        }

        return new GitHubDone(GitHubText.Cut(text.ToString()), pull.Status, null, answers);
    }

    /// <summary><c>checks_view</c> and <c>checks_wait</c>: the commit the call names, or the head of the pull request it names.</summary>
    public async Task<GitHubDone> ChecksAsync(string repository, JsonElement arguments, bool wait, CancellationToken cancellationToken)
    {
        string repos = GitHubRequests.Repos(repository);
        string? commit = GitHubRequests.Text(arguments, "ref");
        string heading = string.Empty;
        var answers = new List<(GitHubResponse, string)>();
        if (commit is null)
        {
            string number = GitHubRequests.Number(arguments, "number");
            GitHubResponse pull = await gitHub.SendAsync(operation, GitHubRequests.Get(repos + "/pulls/" + number), cancellationToken).ConfigureAwait(false);
            answers.Add((pull, "github.pull"));
            if (!pull.Succeeded)
            {
                return Failed(pull);
            }

            using JsonDocument document = JsonDocument.Parse(pull.Body);
            commit = document.RootElement.GetProperty("head").GetProperty("sha").GetString() ?? string.Empty;
            heading = string.Create(CultureInfo.InvariantCulture, $"Pull request #{number}, at {(commit.Length >= 7 ? commit[..7] : commit)}:\n");
        }

        if (wait)
        {
            TimeSpan most = arguments.TryGetProperty("timeout", out JsonElement seconds) && seconds.TryGetInt32(out int given) ? TimeSpan.FromSeconds(given) : DefaultWait;
            GitHubChecksWait waited = await gitHub.WaitChecksAsync(operation, repository, commit, most, cancellationToken).ConfigureAwait(false);
            answers.Add((waited.Statuses, "github.statuses"));
            answers.Add((waited.Checks, "github.response"));
            string state = waited.Settled
                ? "Every check has finished.\n"
                : string.Create(CultureInfo.InvariantCulture, $"Checks were still running when the wait ended after {(int)waited.Waited.TotalSeconds} seconds; wait again, or carry on and look later.\n");
            string read = GitHubText.Checks([new("statuses", waited.Statuses, GitHubCalls.Unread(waited.Statuses)), new("checks", waited.Checks, GitHubCalls.Unread(waited.Checks))]);
            bool any = waited.Statuses.Succeeded || waited.Checks.Succeeded;
            string text = heading + state + read;
            return new GitHubDone(text, waited.Checks.Status, any ? null : new ToolException(ErrorCodes.GitHubStatus, text), answers);
        }

        string checksPath = repos + "/commits/" + Uri.EscapeDataString(commit) + "/check-runs" + GitHubRequests.Query(arguments, state: null);
        GitHubDone checks = await GitHubCalls.ChecksAsync(gitHub, operation, GitHubRequests.Get(checksPath), commit, cancellationToken).ConfigureAwait(false);
        return checks with { Text = heading + checks.Text, Answers = [.. answers, .. checks.Answers] };
    }

    /// <summary><c>run_view</c>: the workflow run and its jobs.</summary>
    public async Task<GitHubDone> RunAsync(string repository, string run, CancellationToken cancellationToken)
    {
        string runs = GitHubRequests.Repos(repository) + "/actions/runs/" + run;
        GitHubResponse answer = await gitHub.SendAsync(operation, GitHubRequests.Get(runs), cancellationToken).ConfigureAwait(false);
        if (!answer.Succeeded)
        {
            return Failed(answer);
        }

        var text = new StringBuilder();
        using (JsonDocument document = JsonDocument.Parse(answer.Body))
        {
            GitHubThreads.Run(text, document.RootElement);
        }

        (GitHubResponse? jobs, string? unread) = await TryAsync(GitHubRequests.Get(runs + "/jobs?per_page=100"), cancellationToken).ConfigureAwait(false);
        Section(text, jobs, unread, "the jobs", static (into, root) => GitHubThreads.Jobs(into, root));
        List<(GitHubResponse, string)> answers = [(answer, "github.response")];
        if (jobs is not null)
        {
            answers.Add((jobs, "github.jobs"));
        }

        return new GitHubDone(GitHubText.Cut(text.ToString()), answer.Status, null, answers);
    }

    /// <summary><c>job_log</c>: the part of the job's log around its first error. The Host follows GitHub's redirect to its log storage.</summary>
    public async Task<GitHubDone> LogAsync(string repository, string job, CancellationToken cancellationToken)
    {
        GitHubResponse answer = await gitHub.SendAsync(operation, GitHubRequests.Get(GitHubRequests.Repos(repository) + "/actions/jobs/" + job + "/logs"), cancellationToken).ConfigureAwait(false);
        if (!answer.Succeeded)
        {
            return Failed(answer);
        }

        string log = Encoding.UTF8.GetString(answer.Body.Span);
        string text = (answer.Truncated ? "The log is long; its end was read.\n" : string.Empty) + GitHubThreads.LogTail(log);
        return new GitHubDone(text, answer.Status, null, [(answer, "github.log")]);
    }

    /// <summary><c>pr_ready</c>: the pull request's node id from the REST API, then GitHub's one mutation for it.</summary>
    public async Task<GitHubDone> ReadyAsync(string repository, string number, CancellationToken cancellationToken)
    {
        GitHubResponse pull = await gitHub.SendAsync(operation, GitHubRequests.Get(GitHubRequests.Repos(repository) + "/pulls/" + number), cancellationToken).ConfigureAwait(false);
        if (!pull.Succeeded)
        {
            return Failed(pull);
        }

        string node;
        using (JsonDocument document = JsonDocument.Parse(pull.Body))
        {
            if (!GitHubText.Bool(document.RootElement, "draft"))
            {
                return new GitHubDone($"Pull request #{number} is not a draft; it is ready for review already.\n", pull.Status, null, [(pull, "github.pull")]);
            }

            node = GitHubText.Str(document.RootElement, "node_id");
        }

        GitHubResponse ready = await gitHub.SendAsync(operation, GitHubRequests.Ready(repository, node, number), cancellationToken).ConfigureAwait(false);
        if (ready.Succeeded && GraphQlError(ready.Body.Span) is { } error)
        {
            string text = "GitHub did not mark the pull request ready: " + error;
            return new GitHubDone(text, ready.Status, new ToolException(ErrorCodes.GitHubStatus, text), [(pull, "github.pull"), (ready, "github.response")]);
        }

        (string said, ToolException? failure) = GitHubCalls.Answer("pr_ready", ready);
        return new GitHubDone(failure is null ? $"Pull request #{number} is ready for review.\n" : said, ready.Status, failure, [(pull, "github.pull"), (ready, "github.response")]);
    }

    /// <summary>
    /// <c>issue_edit</c> that opens or closes: only of an issue. A pull request is closed with <c>pr_close</c>, a merge-class action, so
    /// changing an issue can never close one.
    /// </summary>
    public async Task<GitHubDone> IssueEditAsync(string repository, JsonElement arguments, CancellationToken cancellationToken)
    {
        string number = GitHubRequests.Number(arguments, "number");
        if (GitHubRequests.Text(arguments, "state") is not null)
        {
            GitHubResponse issue = await gitHub.SendAsync(operation, GitHubRequests.Get(GitHubRequests.Repos(repository) + "/issues/" + number), cancellationToken).ConfigureAwait(false);
            if (!issue.Succeeded)
            {
                return Failed(issue);
            }

            using JsonDocument document = JsonDocument.Parse(issue.Body);
            if (document.RootElement.TryGetProperty("pull_request", out JsonElement pull) && pull.ValueKind == JsonValueKind.Object)
            {
                string text = $"#{number} is a pull request: close it with pr_close or reopen it with pr_reopen. Nothing was changed.";
                return new GitHubDone(text, issue.Status, new ToolException(ErrorCodes.ToolArgumentsInvalid, text), [(issue, "github.issue")]);
            }
        }

        return await SingleAsync("issue_edit", GitHubRequests.Build("issue_edit", arguments, repository), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>GraphQL's first error message in a 200 answer; null when it has none.</summary>
    internal static string? GraphQlError(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("errors", out JsonElement errors)
                && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0
                    ? GitHubText.OneLine(GitHubText.Str(errors[0], "message") is { Length: > 0 } message ? message : "an error without a message")
                    : null;
        }
        catch (JsonException)
        {
            return "its answer is not JSON";
        }
    }

    private static GitHubDone Failed(GitHubResponse response)
    {
        string text = GitHubCalls.Said(response);
        return new GitHubDone(text, response.Status, new ToolException(ErrorCodes.GitHubStatus, text), [(response, "github.response")]);
    }

    private static void Section(StringBuilder text, GitHubResponse? answer, string? unread, string what, Action<StringBuilder, JsonElement> write)
    {
        if (answer is { Succeeded: true })
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(answer.Body);
                write(text, document.RootElement);
                return;
            }
            catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                unread = "GitHub's answer is not the JSON it should be.";
            }
        }

        text.Append("\nCould not read ").Append(what).Append(": ").Append(GitHubText.OneLine(unread ?? (answer is null ? "nothing came back" : GitHubCalls.Said(answer)))).Append('\n');
    }

    private async Task<(GitHubResponse? Answer, string? Unread)> TryAsync(GitHubRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return (await gitHub.SendAsync(operation, request, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Ag1Exception unsent)
        {
            return (null, unsent.Message);
        }
    }
}
