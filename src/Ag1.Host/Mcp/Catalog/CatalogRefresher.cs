using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Reads the official MCP registry again (the owner's request of 2026-12-03): when the owner asks, and when the owner opens the directory
/// and the copy held is the shipped one or older than a day (D-P8-55), but not again within <see cref="AfterFailure"/> of a reading that
/// failed. Through the Host's one egress, to the registry's host alone (https on 443, its addresses public, no redirect followed), a page
/// of 100 servers at a time following the registry's cursor, each page within <see cref="PageLimit"/> and <see cref="MaxPageBytes"/>,
/// the whole within <see cref="TotalLimit"/>, <see cref="MaxPages"/> pages and <see cref="MaxTotalBytes"/>. The first reading reads every
/// server; once a reading is kept, the next asks only for what changed since (<c>updated_since</c>, which lists deleted servers too) and
/// merges it into the kept copy. Pages are written to a file as they come; what was read replaces the catalog only when every page was.
/// </summary>
internal sealed class CatalogRefresher(IEgressClient egress, CatalogStore store, TimeProvider time, bool offline = false, Func<bool>? metered = null)
{
    /// <summary>The registry's origin: the only host a refresh reaches.</summary>
    public const string Registry = "https://registry.modelcontextprotocol.io";

    /// <summary>The most a page may take.</summary>
    public static readonly TimeSpan PageLimit = TimeSpan.FromSeconds(20);

    /// <summary>The most a whole reading may take: the first, of every server, took 4.7 minutes through this egress on 3 Dec 2026 (815 pages, 74 MB).</summary>
    public static readonly TimeSpan TotalLimit = TimeSpan.FromMinutes(30);

    /// <summary>How long after a failed reading opening the directory does not read the registry again; the button still does.</summary>
    public static readonly TimeSpan AfterFailure = TimeSpan.FromHours(6);

    /// <summary>How far before the last reading a reading of changes starts, so that a change made while it ran is not missed.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromHours(1);

    /// <summary>The most pages a reading reads: 200,000 servers.</summary>
    public const int MaxPages = 2_000;

    /// <summary>The most bytes of one page.</summary>
    public const int MaxPageBytes = 4 * 1024 * 1024;

    /// <summary>The most bytes of a whole reading.</summary>
    public const long MaxTotalBytes = 512L * 1024 * 1024;

    private static readonly EgressScope Scope = new([Registry], Local: false);
    private int _running;
    private DateTimeOffset? _failedAt;

    /// <summary>Told how many servers the running reading has read, after each page.</summary>
    public Action<int>? Progress { get; set; }

    /// <summary>Whether a reading runs now.</summary>
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>
    /// Whether opening the directory should read the registry now: the copy is stale, none runs, none failed lately, and nothing holds a
    /// reading back (<see cref="HeldBack"/>).
    /// </summary>
    public bool IsDue
    {
        get
        {
            DateTimeOffset? failed = _failedAt;
            return store.IsStale && !IsRunning && (failed is null || time.GetUtcNow() - failed.Value >= AfterFailure) && HeldBack is null;
        }
    }

    /// <summary>
    /// Why opening the directory does not read the registry on its own, in a sentence; null when nothing holds it back. Offline nothing is
    /// read; over a connection Windows marks as metered, 74 MB are not read unasked, and the refresh button still reads.
    /// </summary>
    public string? HeldBack =>
        offline ? "AG1 Sharp is offline, so the directory is not updated from the MCP registry."
        : metered?.Invoke() == true ? "This PC is on a metered connection, so the directory is not updated on its own. Refresh reads it now."
        : null;

    /// <summary>Reads the registry and keeps what it read; answers how many servers the catalog holds after it.</summary>
    /// <exception cref="Ag1Exception">The registry could not be read in full; the catalog is kept as it was and says why.</exception>
    public async Task<int> RefreshAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            throw Failed("The directory is being read already; it is shown when the reading ends.");
        }

        try
        {
            using var whole = new CancellationTokenSource(TotalLimit, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, whole.Token);
            try
            {
                int count = await ReadAllAsync(linked.Token).ConfigureAwait(false);
                _failedAt = null;
                return count;
            }
            catch (OperationCanceledException) when (whole.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw Kept($"the registry took longer than {TotalLimit.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes");
            }
            catch (Ag1Exception failed) when (!cancellationToken.IsCancellationRequested)
            {
                throw Kept(failed.Message);
            }
            catch (Exception failed) when ((failed is IOException or UnauthorizedAccessException or InvalidDataException) && !cancellationToken.IsCancellationRequested)
            {
                throw Kept("what was read could not be kept on this PC");
            }
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<int> ReadAllAsync(CancellationToken cancellationToken)
    {
        McpCatalogSince since = Since();
        string partial = store.File + ".partial";
        Directory.CreateDirectory(Path.GetDirectoryName(store.File)!);
        try
        {
            using (var writer = new CatalogFileWriter(partial))
            {
                (bool changed, string? etag) = await ReadPagesAsync(since, writer, cancellationToken).ConfigureAwait(false);
                if (!changed)
                {
                    // The registry said nothing changed since the last reading.
                    store.Unchanged(time.GetUtcNow());
                    return (await store.IndexAsync(cancellationToken).ConfigureAwait(false)).Count;
                }

                if (since.From is not null)
                {
                    writer.Merge(store.File);
                }

                writer.Finish(Registry, time.GetUtcNow(), etag);
            }

            store.Keep(partial);
            return (await store.IndexAsync(cancellationToken).ConfigureAwait(false)).Count;
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <summary>A whole reading the first time, or one of the changes since the kept reading.</summary>
    private McpCatalogSince Since()
    {
        if (store.Source.Bundled || !File.Exists(store.File)
            || !DateTimeOffset.TryParse(store.Source.FetchedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset fetched))
        {
            return new McpCatalogSince(null, null);
        }

        return new McpCatalogSince(fetched - Overlap, store.ETag);
    }

    /// <summary>Every page along the cursor into <paramref name="writer"/>: whether anything changed, and the first page's <c>ETag</c>.</summary>
    private async Task<(bool Changed, string? ETag)> ReadPagesAsync(McpCatalogSince since, CatalogFileWriter writer, CancellationToken cancellationToken)
    {
        string? cursor = null;
        string? etag = null;
        long total = 0;
        int read = 0;
        for (int page = 0; page < MaxPages; page++)
        {
            (JsonDocument? document, string? pageTag, long bytes) = await PageAsync(since.From, cursor, page == 0 ? since.ETag : null, cancellationToken).ConfigureAwait(false);
            if (document is null)
            {
                return (false, since.ETag);
            }

            using (document)
            {
                etag = page == 0 ? pageTag : etag;
                total += bytes;
                if (total > MaxTotalBytes)
                {
                    throw Failed($"the registry's list was larger than {MaxTotalBytes / (1024 * 1024)} MiB");
                }

                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("servers", out JsonElement servers) || servers.ValueKind != JsonValueKind.Array)
                {
                    throw Failed("the registry's answer was not a list of servers");
                }

                foreach (JsonElement record in servers.EnumerateArray())
                {
                    writer.Add(record);
                    read++;
                }

                Progress?.Invoke(read);
                cursor = CatalogText.Member(root.TryGetProperty("metadata", out JsonElement metadata) ? metadata : default, "nextCursor");
            }

            if (string.IsNullOrEmpty(cursor))
            {
                return (true, etag);
            }

            if (cursor.Length > 512 || cursor.Any(char.IsControl))
            {
                throw Failed("the registry's cursor was not one that can be sent back");
            }
        }

        throw Failed($"the registry lists more than {MaxPages * 100:N0} servers, more than AG1 Sharp reads");
    }

    /// <summary>One page: its document, its <c>ETag</c> and size; no document when the registry answered 304 to the <c>ETag</c> given.</summary>
    private async Task<(JsonDocument? Document, string? ETag, long Bytes)> PageAsync(DateTimeOffset? since, string? cursor, string? etag, CancellationToken cancellationToken)
    {
        string query = "limit=100&version=latest"
            + (since is { } from ? "&updated_since=" + Uri.EscapeDataString(from.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)) : string.Empty)
            + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));
        List<KeyValuePair<string, string>> headers = [new("Accept", "application/json")];
        if (etag is not null)
        {
            headers.Add(new("If-None-Match", etag));
        }

        var request = new EgressRequest("GET", new Uri(Registry + "/v0.1/servers?" + query), headers, [], Body: null, Scope);
        using var page = new CancellationTokenSource(PageLimit, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, page.Token);
        EgressResponse response;
        try
        {
            response = await egress.SendAsync(request, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (page.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw Failed($"a page took longer than {PageLimit.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds");
        }

        await using (response.ConfigureAwait(false))
        {
            if (response.Status == 304 && etag is not null)
            {
                return (null, etag, 0);
            }

            if (response.Status != 200)
            {
                throw Failed(string.Create(CultureInfo.InvariantCulture, $"the registry answered {response.Status}"));
            }

            byte[] body = await ReadAsync(response.Body, linked.Token).ConfigureAwait(false);
            string? tag = response.Headers.FirstOrDefault(static header => string.Equals(header.Key, "ETag", StringComparison.OrdinalIgnoreCase)).Value;
            try
            {
                return (JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 }), tag is { Length: <= 256 } ? tag : null, body.Length);
            }
            catch (JsonException)
            {
                throw Failed("the registry's answer could not be read");
            }
        }
    }

    private static async Task<byte[]> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        byte[] buffer = new byte[64 * 1024];
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (kept.Length + read > MaxPageBytes)
            {
                throw Failed($"a page of the registry was larger than {MaxPageBytes / (1024 * 1024)} MiB");
            }

            await kept.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return kept.ToArray();
    }

    /// <summary>The refusal of a reading that did not read the registry in full: the catalog is kept and says why, and it is remembered.</summary>
    private Ag1Exception Kept(string why)
    {
        _failedAt = time.GetUtcNow();
        Contracts.Ipc.McpCatalogSourceBody source = store.Source;
        string copy = source.Bundled ? "the copy that came with AG1 Sharp"
            : DateTimeOffset.TryParse(source.FetchedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset at)
                ? "the copy read on " + at.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
                : "the copy read before";
        string said = $"The directory could not be updated from the MCP registry ({why}), so {copy} is still shown.";
        store.Failed(said);
        return new Ag1Exception(ErrorCodes.McpCatalogUnavailable, said);
    }

    private static Ag1Exception Failed(string why) => new(ErrorCodes.McpCatalogUnavailable, why);

    /// <summary>Where a reading starts: everything (null) or the changes since a time, with the <c>ETag</c> of the kept reading.</summary>
    private sealed record McpCatalogSince(DateTimeOffset? From, string? ETag);
}
