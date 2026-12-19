using System.Text.Json;
using Ag1.Domain.GitHub;

namespace Ag1.Host.GitHub;

/// <summary>
/// Waiting for a commit's checks inside the Host (GitHub stage 2): its combined status and its check runs are read, then read again after
/// 10 seconds, then at intervals half as long again each time up to a minute, until all have finished or the time allowed runs out. Each
/// read after the first is conditional (<see cref="GitHubClient"/> asks with <c>If-None-Match</c>), so one that finds nothing changed costs
/// nothing of the hourly limit. A commit with no checks at all is waited for 30 seconds, the time a push's workflows take to appear.
/// </summary>
internal static class GitHubWaiting
{
    /// <summary>The first pause.</summary>
    public static readonly TimeSpan First = TimeSpan.FromSeconds(10);

    /// <summary>The longest pause.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(1);

    /// <summary>How long a commit with no checks yet is waited for.</summary>
    public static readonly TimeSpan NoneYet = TimeSpan.FromSeconds(30);

    /// <summary>Waits at most <paramref name="most"/> for the checks of <paramref name="commit"/> in <paramref name="repository"/>.</summary>
    public static async Task<GitHubChecksWait> WaitAsync(GitHubClient client, string repository, string commit, TimeSpan most, TimeProvider time, CancellationToken cancellationToken)
    {
        int identity = client.Account;
        string root = "/repos/" + string.Join('/', repository.Split('/').Select(Uri.EscapeDataString)) + "/commits/" + Uri.EscapeDataString(commit);
        DateTimeOffset start = time.GetUtcNow();
        TimeSpan pause = First;
        int reads = 0;
        while (true)
        {
            GitHubAnswer statuses = await client.SendAsync("GET", root + "/status", GitHubRequest.Json, null, GitHubActionClass.Read, repository, cancellationToken, identity).ConfigureAwait(false);
            GitHubAnswer checks = await client.SendAsync("GET", root + "/check-runs?per_page=100", GitHubRequest.Json, null, GitHubActionClass.Read, repository, cancellationToken, identity).ConfigureAwait(false);
            reads++;
            TimeSpan waited = time.GetUtcNow() - start;
            bool settled = Settled(statuses, checks, waited);
            if (settled || waited + pause > most || (!statuses.Succeeded && !checks.Succeeded))
            {
                return new GitHubChecksWait(settled, Response(statuses), Response(checks), reads, waited);
            }

            await Task.Delay(pause, time, cancellationToken).ConfigureAwait(false);
            pause = TimeSpan.FromTicks(Math.Min(Longest.Ticks, pause.Ticks * 3 / 2));
        }
    }

    /// <summary>The answer as the Kernel reads it.</summary>
    public static GitHubResponse Response(GitHubAnswer answer) =>
        new(answer.Status, answer.Header("Content-Type"), answer.Body, answer.Truncated, answer.Succeeded ? null : answer.Problem);

    /// <summary>Whether every status and check run has finished; with none of either, only once <see cref="NoneYet"/> has passed.</summary>
    internal static bool Settled(GitHubAnswer statuses, GitHubAnswer checks, TimeSpan waited)
    {
        (int count, bool pending) status = statuses.Succeeded ? Count(statuses.Body, "statuses", static item => Text(item, "state") is "pending") : (0, false);
        (int count, bool pending) runs = checks.Succeeded ? Count(checks.Body, "check_runs", static item => Text(item, "status") is not "completed") : (0, false);
        if (status.pending || runs.pending)
        {
            return false;
        }

        return status.count + runs.count > 0 || waited >= NoneYet;
    }

    private static (int Count, bool Pending) Count(byte[] body, string member, Func<JsonElement, bool> pending)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty(member, out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            {
                return (0, false);
            }

            return (items.GetArrayLength(), items.EnumerateArray().Any(pending));
        }
        catch (JsonException)
        {
            return (0, false);
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
