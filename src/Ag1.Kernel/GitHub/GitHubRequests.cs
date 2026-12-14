using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// The REST requests the <c>github</c> tool's actions make (GitHub stage 2), from a call's arguments and the repository it works on: each
/// path under <c>/repos/</c> with every segment encoded, its method, its body, and the class of its action from
/// <see cref="GitHubActions"/>. The actions that read several things (<c>pr_view</c>, the checks, <c>run_view</c>, <c>job_log</c>) and
/// the git actions are put together by <see cref="GitHubReads"/> and <see cref="GitHubGitCalls"/> from requests made here.
/// </summary>
internal static class GitHubRequests
{
    /// <summary>The fixed mutation that marks a pull request ready for review, the one GraphQL request the Host sends.</summary>
    public const string ReadyMutation = GitHubRequest.ReadyMutation;

    /// <summary>The request of a single-request action.</summary>
    /// <exception cref="ToolException">The action is not one of them.</exception>
    public static GitHubRequest Build(string action, JsonElement arguments, string repository)
    {
        string repos = Repos(repository);
        string number = Number(arguments, "number");
        GitHubActionClass actionClass = GitHubActions.ClassOf(action);
        string? what = WhatOf(action, arguments);
        return action switch
        {
            "repo_view" => Get(repos),
            "issue_list" => Get(repos + "/issues" + Query(arguments, "state")),
            "pr_list" => Get(repos + "/pulls" + Query(arguments, "state")),
            "issue_view" => Get(repos + "/issues/" + number),
            "issue_search" => new GitHubRequest("GET", "/search/issues?q=" + Uri.EscapeDataString("repo:" + repository + " " + Text(arguments, "q")) + Query(arguments, null, "&"), GitHubRequest.Json, Repository: repository),
            "pr_files" => Get(repos + "/pulls/" + number + "/files" + Query(arguments, null)),
            "pr_diff" => new GitHubRequest("GET", repos + "/pulls/" + number, GitHubRequest.Diff),
            "file_view" => new GitHubRequest(
                "GET",
                repos + "/contents/" + string.Join('/', (Text(arguments, "path") ?? string.Empty).Split('/').Select(Uri.EscapeDataString))
                    + (Text(arguments, "ref") is { } version ? "?ref=" + Uri.EscapeDataString(version) : string.Empty),
                GitHubRequest.Raw),
            "issue_create" => Write("POST", repos + "/issues", actionClass, what, writer =>
            {
                writer.WriteString("title", Text(arguments, "title"));
                Optional(writer, arguments, "body");
                Strings(writer, arguments, "labels");
                Strings(writer, arguments, "assignees");
            }),
            "issue_edit" => Write("PATCH", repos + "/issues/" + number, actionClass, what, writer =>
            {
                Strings(writer, arguments, "labels");
                Strings(writer, arguments, "assignees");
                if (Text(arguments, "state") is "open" or "closed")
                {
                    writer.WriteString("state", Text(arguments, "state"));
                }
            }),
            "issue_comment" => Write("POST", repos + "/issues/" + number + "/comments", actionClass, what, writer => writer.WriteString("body", Text(arguments, "body"))),
            "pr_create" => Write("POST", repos + "/pulls", actionClass, what, writer =>
            {
                writer.WriteString("title", Text(arguments, "title"));
                writer.WriteString("head", Text(arguments, "head"));
                writer.WriteString("base", Text(arguments, "base"));
                Optional(writer, arguments, "body");
                writer.WriteBoolean("draft", Draft(arguments));
            }),
            "pr_update" => Write("PATCH", repos + "/pulls/" + number, actionClass, what, writer =>
            {
                Optional(writer, arguments, "title");
                Optional(writer, arguments, "body");
            }),
            "pr_reply" => Write("POST", repos + "/pulls/" + number + "/comments/" + Number(arguments, "comment_id") + "/replies", actionClass, what, writer => writer.WriteString("body", Text(arguments, "body"))),
            "pr_reviewers" => Write("POST", repos + "/pulls/" + number + "/requested_reviewers", actionClass, what, writer => Strings(writer, arguments, "reviewers")),
            "pr_close" => Write("PATCH", repos + "/pulls/" + number, actionClass, what, static writer => writer.WriteString("state", "closed")),
            "pr_reopen" => Write("PATCH", repos + "/pulls/" + number, actionClass, what, static writer => writer.WriteString("state", "open")),
            "pr_merge" => Write("PUT", repos + "/pulls/" + number + "/merge", actionClass, what, writer => writer.WriteString("merge_method", Text(arguments, "merge_method") ?? "merge")),
            "run_rerun" => Write("POST", repos + "/actions/runs/" + Number(arguments, "run_id") + "/rerun-failed-jobs", actionClass, what, static _ => { }),
            _ => throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"'{action}' is not an action of github made of one request."),
        };
    }

    /// <summary>The GraphQL request that marks the pull request whose node id is <paramref name="node"/> ready for review.</summary>
    public static GitHubRequest Ready(string repository, string node, string number) =>
        Write("POST", "/graphql", GitHubActionClass.PullRequest, "mark pull request #" + number + " ready for review", writer =>
        {
            writer.WriteString("query", ReadyMutation);
            writer.WriteStartObject("variables");
            writer.WriteString("id", node);
            writer.WriteEndObject();
        }) with
        { Repository = repository };

    /// <summary>Whether a <c>pr_create</c> opens a draft: unless <c>draft</c> is false.</summary>
    public static bool Draft(JsonElement arguments) => !(arguments.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.False);

    /// <summary>What a write does, in the words of its approval and of the record; null for a read.</summary>
    public static string? WhatOf(string action, JsonElement arguments)
    {
        string number = "#" + Number(arguments, "number");
        return action switch
        {
            "issue_create" => "open an issue: " + Text(arguments, "title"),
            "issue_edit" => Text(arguments, "state") switch
            {
                "closed" => "close issue " + number,
                "open" => "reopen issue " + number,
                _ => "change the labels or assignees of issue " + number,
            },
            "issue_comment" => "comment on " + number,
            "pr_create" => $"open a {(Draft(arguments) ? "draft " : string.Empty)}pull request from {Text(arguments, "head")} into {Text(arguments, "base")}",
            "pr_update" => "edit pull request " + number,
            "pr_ready" => "mark pull request " + number + " ready for review",
            "pr_reply" => "reply to line comment " + Number(arguments, "comment_id") + " on " + number,
            "pr_reviewers" => "ask " + string.Join(", ", Logins(arguments, "reviewers")) + " to review " + number,
            "pr_close" => "close pull request " + number,
            "pr_reopen" => "reopen pull request " + number,
            "pr_merge" => $"merge pull request {number} ({Text(arguments, "merge_method") ?? "merge"})",
            "run_rerun" => "re-run the failed jobs of workflow run " + Number(arguments, "run_id"),
            "push" => "push " + (Text(arguments, "branch") ?? "the current branch") + (arguments.TryGetProperty("force", out JsonElement force) && force.ValueKind == JsonValueKind.True ? ", forced if it must be" : string.Empty),
            _ => null,
        };
    }

    /// <summary>The path of <paramref name="repository"/> under the API, each part encoded.</summary>
    public static string Repos(string repository) => "/repos/" + string.Join('/', repository.Split('/', 2).Select(Uri.EscapeDataString));

    /// <summary>A read of the API's JSON.</summary>
    public static GitHubRequest Get(string path) => new("GET", path, GitHubRequest.Json);

    /// <summary>A whole number member as text; empty when absent.</summary>
    public static string Number(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.TryGetInt64(out long number) ? number.ToString(CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>A string member; null when absent.</summary>
    public static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A list's query: its state, then <c>per_page</c> and <c>page</c>, each only when given.</summary>
    public static string Query(JsonElement arguments, string? state, string start = "?")
    {
        var parts = new List<string>();
        if (state is not null && Text(arguments, state) is { } chosen)
        {
            parts.Add("state=" + Uri.EscapeDataString(chosen));
        }

        foreach (string member in (ReadOnlySpan<string>)["per_page", "page"])
        {
            if (Number(arguments, member) is { Length: > 0 } value)
            {
                parts.Add(member + "=" + value);
            }
        }

        return parts.Count == 0 ? string.Empty : start + string.Join('&', parts);
    }

    private static IEnumerable<string> Logins(JsonElement arguments, string member) =>
        arguments.TryGetProperty(member, out JsonElement list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(static login => "@" + login.GetString()) : [];

    private static GitHubRequest Write(string method, string path, GitHubActionClass actionClass, string? what, Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        return new GitHubRequest(method, path, GitHubRequest.Json, buffer.WrittenMemory.ToArray(), actionClass, what);
    }

    private static void Optional(Utf8JsonWriter writer, JsonElement arguments, string member)
    {
        if (Text(arguments, member) is { } text)
        {
            writer.WriteString(member, text);
        }
    }

    private static void Strings(Utf8JsonWriter writer, JsonElement arguments, string member)
    {
        if (arguments.TryGetProperty(member, out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray(member);
            foreach (JsonElement item in list.EnumerateArray())
            {
                writer.WriteStringValue(item.GetString());
            }

            writer.WriteEndArray();
        }
    }
}
