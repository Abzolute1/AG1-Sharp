using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.GitHub;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// What the model reads of GitHub's answers (plan revision 114, design notes C13): for each action the members that
/// say what a repository, an issue, a pull request or a check run is, without the API's many links; a diff and a file as they came. The
/// text is cut at <see cref="MaxChars"/> with a note, at a line's end where it can be.
/// </summary>
internal static class GitHubText
{
    /// <summary>The most characters of an answer the model reads.</summary>
    public const int MaxChars = 48 * 1024;

    /// <summary>The most characters of GitHub's message kept in a failure.</summary>
    public const int MaxMessage = 300;

    /// <summary>The text of a successful answer to <paramref name="action"/>.</summary>
    /// <exception cref="JsonException">The answer is not JSON where JSON was asked for.</exception>
    /// <exception cref="InvalidOperationException">A member is not of the kind the action returns.</exception>
    public static string Of(string action, GitHubResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (GitHubAnswers.Fixed(action) is { } said)
        {
            return said;
        }

        if (string.Equals(action, "pr_diff", StringComparison.Ordinal))
        {
            return Cut(Raw(response, "diff"));
        }

        if (string.Equals(action, "file_view", StringComparison.Ordinal) && !LooksLikeJsonArray(response.Body.Span))
        {
            return Cut(Raw(response, "file"));
        }

        using JsonDocument document = JsonDocument.Parse(response.Body);
        JsonElement root = document.RootElement;
        var text = new StringBuilder();
        switch (action)
        {
            case "repo_view":
                Repository(text, root);
                break;
            case "issue_list":
                List(text, root, "issues", Issue);
                break;
            case "pr_list":
                List(text, root, "pull requests", PullLine);
                break;
            case "issue_view":
                Issue(text, root);
                Body(text, root);
                break;
            case "pr_view":
                PullLine(text, root);
                PullDetails(text, root);
                Body(text, root);
                break;
            case "checks_view":
                Checks(text, root);
                break;
            case "file_view":
                Directory(text, root);
                break;
            case "issue_search":
                text.Append(CultureInfo.InvariantCulture, $"{Num(root, "total_count")} found\n");
                List(text, root.GetProperty("items"), "issues or pull requests", Issue);
                break;
            case "pr_files":
                Files(text, root);
                break;
            default:
                GitHubAnswers.Of(text, action, root);
                break;
        }

        return Cut(text.ToString());
    }

    /// <summary>
    /// The text of <c>checks_view</c> from its reads (2026-12-03): the commit's statuses, its check runs, and the workflow runs read when
    /// the check runs could not be; then, on one line each, what could not be read and why.
    /// </summary>
    public static string Checks(IReadOnlyList<GitHubPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var text = new StringBuilder();
        var unread = new List<string>();
        foreach (GitHubPart part in parts)
        {
            if (part.Answer is { Succeeded: true } answer)
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(answer.Body);
                    switch (part.What)
                    {
                        case "statuses":
                            Statuses(text, document.RootElement);
                            break;
                        case "runs":
                            Runs(text, document.RootElement);
                            break;
                        default:
                            Checks(text, document.RootElement);
                            break;
                    }

                    continue;
                }
                catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
                {
                    unread.Add(PartName(part.What) + ": GitHub's answer is not the JSON it should be.");
                    continue;
                }
            }

            if (part.Unread is { } why)
            {
                unread.Add(PartName(part.What) + ": " + OneLine(why));
            }
        }

        foreach (string line in unread)
        {
            text.Append("Could not read ").Append(line).Append('\n');
        }

        return Cut(text.ToString());
    }

    /// <summary>GitHub's <c>message</c> in a failed answer, on one line and cut to <see cref="MaxMessage"/> characters; null when it gives none.</summary>
    public static string? Message(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string line = OneLine(message.GetString()!);
            return line.Length == 0 ? null : line.Length <= MaxMessage ? line : string.Concat(line.AsSpan(0, MaxMessage - 1), "…");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Files(StringBuilder text, JsonElement files)
    {
        if (files.GetArrayLength() == 0)
        {
            text.Append("No files changed.\n");
            return;
        }

        foreach (JsonElement file in files.EnumerateArray())
        {
            text.Append("- ").Append(OneLine(Str(file, "filename"))).Append(" (").Append(Str(file, "status")).Append(CultureInfo.InvariantCulture, $", +{Num(file, "additions")} -{Num(file, "deletions")})\n");
        }
    }

    private static void Repository(StringBuilder text, JsonElement repo)
    {
        text.Append(Str(repo, "full_name")).Append(" (").Append(Str(repo, "visibility") is { Length: > 0 } visibility ? visibility : Bool(repo, "private") ? "private" : "public");
        if (Bool(repo, "archived"))
        {
            text.Append(", archived");
        }

        if (Bool(repo, "fork"))
        {
            text.Append(", a fork");
        }

        text.Append(")\n");
        if (Str(repo, "description") is { Length: > 0 } description)
        {
            text.Append(OneLine(description)).Append('\n');
        }

        text.Append(CultureInfo.InvariantCulture, $"default branch {Str(repo, "default_branch")}; {Num(repo, "stargazers_count")} stars; {Num(repo, "forks_count")} forks; {Num(repo, "open_issues_count")} open issues and pull requests");
        if (Str(repo, "language") is { Length: > 0 } language)
        {
            text.Append("; ").Append(language);
        }

        text.Append('\n').Append(Str(repo, "html_url")).Append('\n');
    }

    internal static void List(StringBuilder text, JsonElement items, string what, Action<StringBuilder, JsonElement> line)
    {
        if (items.GetArrayLength() == 0)
        {
            text.Append("No ").Append(what).Append(".\n");
            return;
        }

        foreach (JsonElement item in items.EnumerateArray())
        {
            line(text, item);
        }
    }

    /// <summary>An issue on one line; one that is a pull request (the issue list holds them too) says so.</summary>
    internal static void Issue(StringBuilder text, JsonElement issue)
    {
        text.Append(CultureInfo.InvariantCulture, $"#{Num(issue, "number")} [{Str(issue, "state")}] ").Append(OneLine(Str(issue, "title")))
            .Append(" — ").Append(GitHubPlain.Author(issue));
        if (issue.TryGetProperty("labels", out JsonElement labels) && labels.ValueKind == JsonValueKind.Array && labels.GetArrayLength() > 0)
        {
            text.Append(" {").Append(string.Join(", ", labels.EnumerateArray().Select(static label => label.ValueKind == JsonValueKind.Object ? Str(label, "name") : label.GetString() ?? string.Empty))).Append('}');
        }

        text.Append(CultureInfo.InvariantCulture, $" ({Num(issue, "comments")} comments)");
        if (issue.TryGetProperty("pull_request", out JsonElement pull) && pull.ValueKind == JsonValueKind.Object)
        {
            text.Append(" [pull request]");
        }

        text.Append('\n');
    }

    internal static void PullLine(StringBuilder text, JsonElement pull)
    {
        text.Append(CultureInfo.InvariantCulture, $"#{Num(pull, "number")} [{Str(pull, "state")}{(Bool(pull, "draft") ? ", draft" : string.Empty)}] ").Append(OneLine(Str(pull, "title")))
            .Append(" — ").Append(GitHubPlain.Author(pull)).Append(" (").Append(Branch(pull, "head")).Append(" → ").Append(Branch(pull, "base")).Append(")\n");
    }

    internal static void PullDetails(StringBuilder text, JsonElement pull)
    {
        string merged = Bool(pull, "merged") ? "merged" : "not merged";
        string mergeable = pull.TryGetProperty("mergeable", out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? (value.GetBoolean() ? "mergeable" : "not mergeable")
            : "mergeability not known yet";
        text.Append(CultureInfo.InvariantCulture, $"{merged}; {mergeable}; {Num(pull, "commits")} commits, +{Num(pull, "additions")} −{Num(pull, "deletions")} in {Num(pull, "changed_files")} files\n");
        text.Append(Str(pull, "html_url")).Append('\n');
    }

    internal static void Body(StringBuilder text, JsonElement item)
    {
        string body = item.TryGetProperty("body", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
        body = GitHubPlain.Clean(body).ReplaceLineEndings("\n").Trim();
        text.Append('\n').Append(body.Length == 0 ? "(no description)" : body).Append('\n');
    }

    internal static void Checks(StringBuilder text, JsonElement root)
    {
        JsonElement runs = root.GetProperty("check_runs");
        text.Append(CultureInfo.InvariantCulture, $"{Num(root, "total_count")} check runs\n");
        foreach (JsonElement run in runs.EnumerateArray())
        {
            string conclusion = Str(run, "conclusion") is { Length: > 0 } concluded ? concluded : "none yet";
            text.Append("- ").Append(OneLine(Str(run, "name"))).Append(": ").Append(Str(run, "status")).Append(", ").Append(conclusion).Append('\n');
        }
    }

    /// <summary>The commit's combined status: its state, then each status on one line.</summary>
    internal static void Statuses(StringBuilder text, JsonElement root)
    {
        JsonElement statuses = root.GetProperty("statuses");
        text.Append(CultureInfo.InvariantCulture, $"Commit statuses: {Str(root, "state")}, {statuses.GetArrayLength()} statuses\n");
        foreach (JsonElement status in statuses.EnumerateArray())
        {
            text.Append("- ").Append(OneLine(Str(status, "context"))).Append(": ").Append(Str(status, "state"));
            if (Str(status, "description") is { Length: > 0 } description)
            {
                text.Append(" (").Append(OneLine(description)).Append(')');
            }

            text.Append('\n');
        }
    }

    /// <summary>The commit's workflow runs, read in place of its check runs.</summary>
    internal static void Runs(StringBuilder text, JsonElement root)
    {
        JsonElement runs = root.GetProperty("workflow_runs");
        text.Append(CultureInfo.InvariantCulture, $"{Num(root, "total_count")} workflow runs\n");
        foreach (JsonElement run in runs.EnumerateArray())
        {
            string conclusion = Str(run, "conclusion") is { Length: > 0 } concluded ? concluded : "none yet";
            text.Append("- ").Append(OneLine(Str(run, "name"))).Append(CultureInfo.InvariantCulture, $" (run {Num(run, "id")}): ").Append(Str(run, "status")).Append(", ").Append(conclusion).Append('\n');
        }
    }

    private static string PartName(string what) => what switch
    {
        "statuses" => "the commit statuses",
        "runs" => "the workflow runs",
        _ => "the check runs",
    };

    private static void Directory(StringBuilder text, JsonElement items)
    {
        text.Append("A directory:\n");
        foreach (JsonElement item in items.EnumerateArray())
        {
            text.Append("- ").Append(Str(item, "name")).Append(" (").Append(Str(item, "type")).Append(")\n");
        }
    }

    /// <summary>A diff or a file as text; one with a NUL byte is binary and is not shown.</summary>
    private static string Raw(GitHubResponse response, string what)
    {
        ReadOnlySpan<byte> body = response.Body.Span;
        if (body.IndexOf((byte)0) >= 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"A binary {what} of {body.Length} bytes; not shown.\n");
        }

        string text = Encoding.UTF8.GetString(body);
        return response.Truncated ? text + $"\n[cut at {GitHubResponse.MaxBytes / (1024 * 1024)} MiB]\n" : text;
    }

    private static bool LooksLikeJsonArray(ReadOnlySpan<byte> body)
    {
        ReadOnlySpan<byte> start = body.TrimStart(" \t\r\n"u8);
        return start.Length > 0 && start[0] == (byte)'[';
    }

    internal static string Cut(string text)
    {
        if (text.Length <= MaxChars)
        {
            return text;
        }

        int end = text.LastIndexOf('\n', MaxChars - 1);
        string kept = end > MaxChars / 2 ? text[..(end + 1)] : text[..MaxChars] + "\n";
        return kept + string.Create(CultureInfo.InvariantCulture, $"[{text.Length - kept.Length} more characters not shown: narrow the request, for example with page and per_page]\n");
    }

    internal static string Str(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    internal static string Num(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetRawText() : "?";

    internal static bool Bool(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static string Branch(JsonElement pull, string name) =>
        pull.TryGetProperty(name, out JsonElement end) ? (Str(end, "label") is { Length: > 0 } label ? label : Str(end, "ref")) : string.Empty;

    internal static string OneLine(string text) =>
        string.Join(' ', GitHubPlain.Clean(text).Split((char[])[' ', '\t', '\n', '\r', '\f', '\v'], StringSplitOptions.RemoveEmptyEntries)).Where(static c => !char.IsControl(c)).ToArray().AsSpan().ToString();
}
