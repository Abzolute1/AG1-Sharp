using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// The text of what <c>pr_view</c>, <c>run_view</c> and <c>job_log</c> read besides the item itself (GitHub stage 2): a pull request's
/// conversation, its reviews and its line comments with their file and line and the id a reply names; a workflow run's jobs and failed
/// steps; and the part of a failed job's log around its first error, without the time at the start of each line.
/// </summary>
internal static partial class GitHubThreads
{
    /// <summary>The most characters of one comment shown.</summary>
    public const int MaxComment = 4000;

    /// <summary>The most lines of a log shown before its first error, and after.</summary>
    public const int Before = 60, After = 40;

    /// <summary>The most lines of a log's end shown when it names no error.</summary>
    public const int Tail = 100;

    /// <summary>The most characters of a log shown.</summary>
    public const int MaxLog = 16 * 1024;

    /// <summary>A pull request's conversation: the comments on it as an issue.</summary>
    public static void Conversation(StringBuilder text, JsonElement comments)
    {
        text.Append(CultureInfo.InvariantCulture, $"\nConversation ({comments.GetArrayLength()} comments):\n");
        foreach (JsonElement comment in comments.EnumerateArray())
        {
            text.Append("- ").Append(GitHubPlain.Author(comment)).Append(Date(comment, "created_at")).Append(": ").Append(Said(comment)).Append('\n');
        }
    }

    /// <summary>Its reviews: who, their verdict and what they wrote.</summary>
    public static void Reviews(StringBuilder text, JsonElement reviews)
    {
        text.Append(CultureInfo.InvariantCulture, $"\nReviews ({reviews.GetArrayLength()}):\n");
        foreach (JsonElement review in reviews.EnumerateArray())
        {
            text.Append("- ").Append(GitHubPlain.Author(review)).Append(' ').Append(GitHubText.Str(review, "state").ToLowerInvariant().Replace('_', ' '));
            string said = Said(review);
            text.Append(said.Length == 0 ? string.Empty : ": " + said).Append('\n');
        }
    }

    /// <summary>Its line comments: the id a reply names, the file and line, who wrote it, and what it answers.</summary>
    public static void LineComments(StringBuilder text, JsonElement comments)
    {
        text.Append(CultureInfo.InvariantCulture, $"\nLine comments ({comments.GetArrayLength()}; reply with pr_reply and the comment_id):\n");
        foreach (JsonElement comment in comments.EnumerateArray())
        {
            string line = GitHubText.Num(comment, "line") is { } at and not "?" ? at : GitHubText.Num(comment, "original_line") + " (outdated)";
            text.Append(CultureInfo.InvariantCulture, $"- comment_id {GitHubText.Num(comment, "id")} ").Append(GitHubText.OneLine(GitHubText.Str(comment, "path"))).Append(':').Append(line)
                .Append(' ').Append(GitHubPlain.Author(comment));
            if (GitHubText.Num(comment, "in_reply_to_id") is { } to and not "?")
            {
                text.Append(" replying to ").Append(to);
            }

            text.Append(": ").Append(Said(comment)).Append('\n');
        }
    }

    /// <summary>A workflow run on one line, with its page.</summary>
    public static void Run(StringBuilder text, JsonElement run)
    {
        string conclusion = GitHubText.Str(run, "conclusion") is { Length: > 0 } concluded ? concluded : "none yet";
        string sha = GitHubText.Str(run, "head_sha");
        text.Append(CultureInfo.InvariantCulture, $"Run {GitHubText.Num(run, "id")} ").Append(GitHubText.OneLine(GitHubText.Str(run, "name"))).Append(": ")
            .Append(GitHubText.Str(run, "status")).Append(", ").Append(conclusion).Append(" on ").Append(GitHubText.OneLine(GitHubText.Str(run, "head_branch")))
            .Append(sha.Length >= 7 ? " (" + sha[..7] + ")" : string.Empty).Append('\n').Append(GitHubText.Str(run, "html_url")).Append('\n');
    }

    /// <summary>A run's jobs, each with its id and the steps that failed.</summary>
    public static void Jobs(StringBuilder text, JsonElement root)
    {
        bool failed = false;
        foreach (JsonElement job in root.GetProperty("jobs").EnumerateArray())
        {
            string conclusion = GitHubText.Str(job, "conclusion") is { Length: > 0 } concluded ? concluded : "none yet";
            text.Append(CultureInfo.InvariantCulture, $"- job_id {GitHubText.Num(job, "id")} ").Append(GitHubText.OneLine(GitHubText.Str(job, "name"))).Append(": ")
                .Append(GitHubText.Str(job, "status")).Append(", ").Append(conclusion).Append('\n');
            failed |= conclusion is "failure" or "timed_out";
            if (job.TryGetProperty("steps", out JsonElement steps) && steps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement step in steps.EnumerateArray().Where(static step => GitHubText.Str(step, "conclusion") is "failure" or "timed_out"))
                {
                    text.Append("  failed step: ").Append(GitHubText.OneLine(GitHubText.Str(step, "name"))).Append('\n');
                }
            }
        }

        if (failed)
        {
            text.Append("Read a failed job's log with job_log and its job_id; re-run the failed jobs with run_rerun.\n");
        }
    }

    /// <summary>
    /// The part of a job's log the model reads: from <see cref="Before"/> lines before its first error to <see cref="After"/> after, else its
    /// last <see cref="Tail"/> lines; each line without its time, and at most <see cref="MaxLog"/> characters.
    /// </summary>
    public static string LogTail(string log)
    {
        ArgumentNullException.ThrowIfNull(log);
        string[] lines = [.. log.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(static line => GitHubPlain.Clean(Stamp().Replace(line, string.Empty, 1)))];
        int error = Array.FindIndex(lines, static line => line.Contains("##[error]", StringComparison.Ordinal));
        if (error < 0)
        {
            error = Array.FindIndex(lines, static line => line.Contains("error", StringComparison.OrdinalIgnoreCase) && !line.Contains("0 error", StringComparison.OrdinalIgnoreCase));
        }

        (int from, int to) = error < 0 ? (Math.Max(0, lines.Length - Tail), lines.Length) : (Math.Max(0, error - Before), Math.Min(lines.Length, error + After + 1));
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Lines {from + 1} to {to} of {lines.Length}{(error < 0 ? ", the end of the log" : ", around the first error")}:\n");
        foreach (string line in lines[from..to])
        {
            text.Append(line).Append('\n');
        }

        return text.Length <= MaxLog ? text.ToString() : string.Concat("[cut]\n", text.ToString().AsSpan(text.Length - MaxLog));
    }

    private static string Said(JsonElement item)
    {
        string body = GitHubPlain.Clean(GitHubText.Str(item, "body")).ReplaceLineEndings("\n").Trim().Replace("\n", "\n  ", StringComparison.Ordinal);
        return body.Length <= MaxComment ? body : string.Concat(body.AsSpan(0, MaxComment), " [cut]");
    }

    private static string Date(JsonElement item, string member) =>
        GitHubText.Str(item, member) is { Length: >= 10 } when ? ", " + when[..10] : string.Empty;

    [GeneratedRegex("^\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}(\\.\\d+)?Z ", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Stamp();
}
