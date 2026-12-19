using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.GitHub;

/// <summary>
/// Every request the Host sends to <c>api.github.com</c>, for the owner and for every session (2026-12-03), through the Host's one egress
/// with the vault's token read at the send. In order: the endpoint must be on <see cref="GitHubEndpoints"/> for the request's class; a
/// rate limit GitHub set holds every request back until it ends; an expiring token is renewed first; a 401 renews the token once and
/// sends again (a refused request had no effect); a primary or secondary rate limit sets when sending resumes, obeying
/// <c>retry-after</c> and backing off further each time; a re-read of the same page asks with <c>If-None-Match</c> and takes a 304 from
/// what it kept. A refusal comes back with its plain-words <see cref="GitHubAnswer.Problem"/>.
/// </summary>
internal sealed class GitHubClient(IEgressClient egress, GitHubTokens tokens, GitHubConnectionStore store, GitHubKnown known, TimeProvider time)
{
    /// <summary>The API's origin, the only one a request reaches.</summary>
    public const string Origin = "https://api.github.com";

    /// <summary>The API version every request names (contract 8; supported until 2028-03-10).</summary>
    public const string ApiVersion = "2022-11-28";

    /// <summary>The most a secondary limit with no <c>retry-after</c> holds requests back.</summary>
    public static readonly TimeSpan LongestBackOff = TimeSpan.FromMinutes(15);

    /// <summary>The least time between two changing requests.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);

    private const int MaxKept = 64;
    private const int MaxKeptBytes = 1024 * 1024;
    private static readonly EgressScope Scope = new([Origin], Local: false);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, GitHubAnswer> _kept = new(StringComparer.Ordinal);
    private readonly Queue<string> _keptOrder = new();
    private DateTimeOffset _resumeAt;
    private DateTimeOffset _lastChange = DateTimeOffset.MinValue;
    private string? _held;
    private int _slowDowns;

    public int Account => tokens.Account;

    /// <summary>Sends one request and answers what GitHub said; a refusal carries its sentence.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="pathAndQuery">The path under the API's origin, every segment encoded.</param>
    /// <param name="accept">The media type asked for.</param>
    /// <param name="body">A write's JSON body; null for a read.</param>
    /// <param name="actionClass">The class of action the request serves.</param>
    /// <param name="repository">The repository it names, <c>owner/name</c>, for the failure sentences; null for none.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="Ag1Exception">Not on the list (<c>AG1-GH-008</c>), held back by a rate limit (<c>AG1-GH-009</c>), or the egress failed.</exception>
    /// <param name="expectedAccount">The account that began a longer Git operation, when applicable.</param>
    public async Task<GitHubAnswer> SendAsync(string method, string pathAndQuery, string accept, ReadOnlyMemory<byte>? body, GitHubActionClass actionClass, string? repository, CancellationToken cancellationToken, int? expectedAccount = null)
    {
        int account = expectedAccount ?? tokens.Account;
        tokens.RequireAccount(account);
        GitHubEndpoints.Check(method, pathAndQuery, actionClass);
        lock (_gate)
        {
            if (time.GetUtcNow() < _resumeAt && _held is { } held)
            {
                throw new Ag1Exception(ErrorCodes.GitHubLimited, held);
            }
        }

        await tokens.ReadyAsync(cancellationToken).ConfigureAwait(false);
        tokens.RequireAccount(account);
        bool read = string.Equals(method, "GET", StringComparison.Ordinal);
        if (!read)
        {
            await PaceAsync(cancellationToken).ConfigureAwait(false);
        }

        int seen = tokens.Generation;
        GitHubAnswer answer = await SendOnceAsync(method, pathAndQuery, accept, body, read, account, cancellationToken).ConfigureAwait(false);
        if (answer.Status == 401 && await tokens.RenewAsync(seen, cancellationToken).ConfigureAwait(false))
        {
            answer = await SendOnceAsync(method, pathAndQuery, accept, body, read, account, cancellationToken).ConfigureAwait(false);
        }

        tokens.RequireAccount(account);
        if (read && answer.Status is 301 or 302 or 303 or 307 && GitHubStorage.IsLogs(pathAndQuery))
        {
            // A job's log is kept in GitHub's storage, which the API sends the reader to, without the token (stage 2).
            GitHubAnswer logs = await GitHubStorage.FollowAsync(egress, answer.Header("Location"), cancellationToken).ConfigureAwait(false);
            tokens.RequireAccount(account);
            return logs;
        }

        if (answer.Succeeded)
        {
            Interlocked.Exchange(ref _slowDowns, 0);
            return answer;
        }

        string? problem = Limited(answer, account) ?? GitHubFailures.Explain(answer.Status, answer.Header, answer.Message, store.Connection?.Way, repository, known.Installations, store.AppSlug);
        if (answer.Status == 401 && store.Connection is { } connection)
        {
            tokens.RequireAccount(account);
            // Renewing did not help: the connection says so until the owner connects again; renewing may have said why already.
            if (connection.Problem is { } already)
            {
                problem = already;
            }
            else
            {
                _ = store.TryUpdate(connection, connection with { Problem = problem });
            }
        }

        return answer with { Problem = problem };
    }

    /// <summary>
    /// Waits until a second has passed since the last changing request, API or git (stage 2: GitHub's guidance for content-creating
    /// requests), then counts this one as the last.
    /// </summary>
    public async Task PaceAsync(CancellationToken cancellationToken)
    {
        TimeSpan wait;
        lock (_gate)
        {
            DateTimeOffset now = time.GetUtcNow();
            DateTimeOffset next = _lastChange + Spacing;
            wait = next > now ? next - now : TimeSpan.Zero;
            _lastChange = wait > TimeSpan.Zero ? next : now;
        }

        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Forgets what was kept for conditional requests and any limit: the account changed.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _kept.Clear();
            _keptOrder.Clear();
            _resumeAt = default;
            _held = null;
            _lastChange = DateTimeOffset.MinValue;
            _slowDowns = 0;
        }
    }

    // A staged credential must never use an installed token's ETag, renewal or error state.
    public Task<GitHubAnswer> CheckCandidateAsync(string reference, CancellationToken cancellationToken) =>
        SendOnceAsync("GET", "/user", "application/vnd.github+json", null, true, tokens.Account, cancellationToken, reference);

    private async Task<GitHubAnswer> SendOnceAsync(string method, string pathAndQuery, string accept, ReadOnlyMemory<byte>? body, bool read, int account, CancellationToken cancellationToken, string? candidate = null)
    {
        SecretHeader authorization = candidate is null
            ? await tokens.AuthorizationAsync(account, git: false, cancellationToken).ConfigureAwait(false)
            : new SecretHeader("Authorization", candidate, "Bearer ");
        string key = account.ToString(CultureInfo.InvariantCulture) + " " + accept + " " + pathAndQuery;
        GitHubAnswer? kept = null;
        List<KeyValuePair<string, string>> headers = [new("Accept", accept), new("X-GitHub-Api-Version", ApiVersion)];
        if (read)
        {
            lock (_gate)
            {
                kept = candidate is null ? _kept.GetValueOrDefault(key) : null;
            }

            if (kept?.Header("ETag") is { } tag)
            {
                headers.Add(new("If-None-Match", tag));
            }
        }
        else
        {
            headers.Add(new("Content-Type", "application/json"));
        }

        var request = new EgressRequest(method, new Uri(Origin + pathAndQuery), headers, [authorization], read ? null : body, Scope);
        EgressResponse response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await using (response.ConfigureAwait(false))
        {
            if (response.Status == 304 && kept is not null)
            {
                tokens.RequireAccount(account);
                return kept with { FromKept = true };
            }

            (byte[] bytes, bool truncated) = await ReadAsync(response.Body, cancellationToken).ConfigureAwait(false);
            var answer = new GitHubAnswer(response.Status, response.Headers, bytes, truncated);
            if (candidate is null)
            {
                tokens.RequireAccount(account);
            }

            if (candidate is null && read && answer.Succeeded && !truncated && bytes.Length <= MaxKeptBytes && answer.Header("ETag") is not null)
            {
                Keep(key, answer, account);
            }

            return answer;
        }
    }

    /// <summary>When the answer is a rate limit: when sending resumes, held for every request until then, and its sentence.</summary>
    private string? Limited(GitHubAnswer answer, int account)
    {
        if (answer.Status is not (403 or 429))
        {
            return null;
        }

        DateTimeOffset now = time.GetUtcNow();
        bool secondary = answer.Message?.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) == true;
        DateTimeOffset resumes;
        string words;
        if (int.TryParse(answer.Header("retry-after"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) && seconds >= 0)
        {
            resumes = now.AddSeconds(Math.Clamp(seconds, 1, 3600) * (1 << Math.Min(Interlocked.Increment(ref _slowDowns) - 1, 4)));
            words = GitHubFailures.SlowDown(resumes);
        }
        else if (string.Equals(answer.Header("x-ratelimit-remaining"), "0", StringComparison.Ordinal) && !secondary)
        {
            resumes = long.TryParse(answer.Header("x-ratelimit-reset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long reset)
                && reset > now.ToUnixTimeSeconds() && reset <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
                ? DateTimeOffset.FromUnixTimeSeconds(reset) : now.AddMinutes(1);
            resumes = resumes < now.AddSeconds(1) ? now.AddMinutes(1) : resumes;
            words = GitHubFailures.HourlyLimit(resumes);
        }
        else if (secondary || answer.Status == 429)
        {
            // No time given: at least a minute, then twice as long each time, up to a quarter of an hour.
            int tries = Interlocked.Increment(ref _slowDowns);
            TimeSpan wait = TimeSpan.FromMinutes(Math.Min(LongestBackOff.TotalMinutes, 1 << Math.Min(tries - 1, 4)));
            resumes = now + wait;
            words = GitHubFailures.SlowDown(resumes);
        }
        else
        {
            return null;
        }

        lock (_gate)
        {
            tokens.RequireAccount(account);
            _resumeAt = resumes;
            _held = words;
        }

        return words;
    }

    private void Keep(string key, GitHubAnswer answer, int account)
    {
        lock (_gate)
        {
            tokens.RequireAccount(account);
            if (!_kept.ContainsKey(key))
            {
                _keptOrder.Enqueue(key);
                while (_keptOrder.Count > MaxKept && _keptOrder.TryDequeue(out string? oldest))
                {
                    _kept.Remove(oldest);
                }
            }

            _kept[key] = answer;
        }
    }

    /// <summary>The body, at most <see cref="GitHubResponse.MaxBytes"/>, and whether there was more.</summary>
    private static async Task<(byte[] Body, bool Truncated)> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        var kept = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[64 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            int room = GitHubResponse.MaxBytes - kept.WrittenCount;
            if (read > room)
            {
                kept.Write(chunk.AsSpan(0, room));
                return (kept.WrittenSpan.ToArray(), true);
            }

            kept.Write(chunk.AsSpan(0, read));
        }

        return (kept.WrittenSpan.ToArray(), false);
    }

    /// <summary>GitHub's <c>message</c> in a JSON body, or null.</summary>
    internal static string? MessageOf(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
