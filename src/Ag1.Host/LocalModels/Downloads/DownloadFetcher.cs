using System.Globalization;
using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.LocalModels.Downloads;

/// <summary>
/// Fetches one file through the Host's own egress (never a contained tool), into its <c>.part</c> file, resuming what is there with an
/// HTTP <c>Range</c> when the server's tag of the file (<c>ETag</c>) is the one it had; a server that ignores the range, or whose file
/// changed, starts the file again. Redirects are followed by hand, each to an <c>https</c> host the source allows, at most
/// <see cref="MaxRedirects"/>. Nothing arriving for <see cref="Idle"/> stops it, resumably. Then the whole file is checked against the
/// SHA-256 its source publishes.
/// </summary>
internal sealed class DownloadFetcher(IEgressClient egress, TimeProvider time)
{
    /// <summary>How long a transfer may bring nothing before it is stopped.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);

    /// <summary>The most redirects followed for one file.</summary>
    public const int MaxRedirects = 8;

    private const int Chunk = 1 << 20;

    /// <summary>Fetches <paramref name="file"/> into its part, from where it stopped; the file as now known (its size and tag).</summary>
    /// <param name="file">The file.</param>
    /// <param name="hosts">The hosts it and its redirects may lead to.</param>
    /// <param name="progress">Told the bytes of the part so far, and the file's size once known.</param>
    /// <param name="remember">Told the file once its size and tag are known, before any byte is written.</param>
    /// <param name="cancellationToken">Stops it, keeping the part.</param>
    /// <exception cref="DownloadFailure">It could not be fetched; whether a resume can continue says the failure.</exception>
    public async Task<DownloadFile> FetchAsync(DownloadFile file, IReadOnlyList<string> hosts, Action<long, long?> progress, Func<DownloadFile, Task> remember, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(remember);
        bool exists = File.Exists(file.PartPath());
        if (exists && (file.CreatedByDownload is false || !file.Unchanged(file.PartPath())))
        {
            throw new DownloadFailure($"A file named {file.Name}.part already exists. Move it away before resuming. It was left untouched.", resumable: true);
        }

        long have = exists ? new FileInfo(file.PartPath()).Length : 0;
        if (file.Bytes is { } size && have >= size)
        {
            if (exists && have == size && file.Sha256 is not null)
            {
                progress(have, size);
                return file;
            }

            // A failed stream can leave exactly the advertised length without having ended
            // cleanly. Without a checksum this does not authorize promotion on restart.
            have = 0;
        }

        progress(have, file.Bytes);
        if (have > 0 && file.Sha256 is null
            && (!System.Net.Http.Headers.EntityTagHeaderValue.TryParse(file.ETag, out var validator)
                || validator.IsWeak || string.Equals(validator.Tag, "*", StringComparison.Ordinal)))
        {
            // Without a digest or strong validator, only a fresh copy can be trusted.
            // Keep the existing part on disk until a full response actually arrives.
            have = 0;
        }

        for (int attempt = 0; ; attempt++)
        {
            EgressResponse response = await OpenAsync(file, have, hosts, cancellationToken).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                if (response.Status == 416 && have > 0 && attempt == 0)
                {
                    // Request a fresh copy without discarding the partial file until it arrives.
                    have = 0;
                    continue;
                }

                if (response.Status is not (200 or 206))
                {
                    throw Status(response.Status, file.Name);
                }

                long? total = Extent(response, have);
                string? tag = response.Header("ETag");
                if (response.Status == 206)
                {
                    bool changed = file.ETag is not null && !string.Equals(file.ETag, tag, StringComparison.Ordinal);
                    if (changed)
                    {
                        have = 0;
                        continue;
                    }
                }
                else
                {
                    // A server ignoring Range has already sent the full response. Use it once.
                    have = 0;
                }

                if (file.Bytes is { } listed && total is { } offered && listed != offered)
                {
                    throw new DownloadFailure($"The server offers {offered:N0} bytes for {file.Name}, but its source lists {listed:N0}. Any partial file was left alone. Check the source before resuming.", resumable: true);
                }

                file = file with { ETag = tag, Bytes = file.Bytes ?? total };
                return await ReceiveAsync(file, response.Body, have, exists, progress, remember, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Whether the file at <paramref name="path"/> has the SHA-256 <paramref name="sha256"/>; <paramref name="progress"/> is told the bytes read.</summary>
    public static async Task<bool> VerifyAsync(string path, string sha256, Action<long> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            byte[] buffer = new byte[Chunk];
            long done = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                done += read;
                progress(done);
            }
        }

        return string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="host"/> is one of <paramref name="hosts"/>: a name, or <c>.suffix</c> for any name under it.</summary>
    public static bool Allowed(string host, IReadOnlyList<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        return hosts.Any(allowed => allowed.StartsWith('.')
            ? host.EndsWith(allowed, StringComparison.OrdinalIgnoreCase) || string.Equals(host, allowed[1..], StringComparison.OrdinalIgnoreCase)
            : string.Equals(host, allowed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Sends the request, following redirects to the allowed hosts, and returns the answer that is not a redirect.</summary>
    private async Task<EgressResponse> OpenAsync(DownloadFile file, long have, IReadOnlyList<string> hosts, CancellationToken cancellationToken)
    {
        var uri = new Uri(file.Url);
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) || !Allowed(uri.IdnHost, hosts))
            {
                throw new DownloadFailure($"{file.Name} leads to {uri.IdnHost}, which is not a place its source publishes from, so nothing was fetched from there.", resumable: false);
            }

            List<KeyValuePair<string, string>> headers = [new("Accept", "*/*")];
            if (have > 0)
            {
                headers.Add(new("Range", string.Create(CultureInfo.InvariantCulture, $"bytes={have}-")));
            }

            var request = new EgressRequest("GET", uri, headers, [], Body: null, new EgressScope([uri.GetLeftPart(UriPartial.Authority)], Local: false));
            EgressResponse response;
            try
            {
                response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Ag1Exception refused) when (!cancellationToken.IsCancellationRequested)
            {
                throw new DownloadFailure($"{uri.IdnHost} could not be reached: {refused.Message} Resume to try again.", resumable: true, refused);
            }

            if (response.Status is not (301 or 302 or 303 or 307 or 308))
            {
                return response;
            }

            string? location = response.Header("Location");
            await response.DisposeAsync().ConfigureAwait(false);
            uri = location is not null && Uri.TryCreate(uri, location, out Uri? next) ? next : throw new DownloadFailure($"The server sent {file.Name} elsewhere without saying where.", resumable: true);
        }

        throw new DownloadFailure($"{file.Name} was sent on more than {MaxRedirects} times; nothing was fetched.", resumable: false);
    }

    /// <summary>Only errors while reading the response indicate a lost connection. A disk error stays a disk error.</summary>
    private static async ValueTask<int> ReadBodyAsync(Stream body, byte[] buffer, long have, CancellationToken cancellationToken)
    {
        try
        {
            return await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception lost) when (lost is IOException or Ag1Exception or HttpRequestException && !cancellationToken.IsCancellationRequested)
        {
            throw new DownloadFailure($"The connection was lost after {Sizes.Words(have)}. Resume to continue from there.", resumable: true, lost);
        }
    }

    /// <summary>Copies the body from <paramref name="start"/> and reports each chunk. A pause longer than <see cref="Idle"/> stops it.</summary>
    private async Task CopyAsync(FileStream part, Stream body, DownloadFile file, long start, Action<long, long?> progress, CancellationToken cancellationToken)
    {
        using var idle = new CancellationTokenSource(Idle, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, idle.Token);
        byte[] buffer = new byte[Chunk];
        long have = start;
        try
        {
            int read;
            while ((read = await ReadBodyAsync(body, buffer, have, linked.Token).ConfigureAwait(false)) > 0)
            {
                if (file.Bytes is { } expected && read > expected - have)
                {
                    throw new DownloadFailure($"The server sent more than the expected size of {file.Name}. Resume to try again.", resumable: true);
                }

                await part.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                have += read;
                idle.CancelAfter(Idle);
                progress(have, file.Bytes);
            }
        }
        catch (OperationCanceledException stalled) when (idle.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new DownloadFailure($"The download stalled: nothing came for {Idle.TotalSeconds:0} seconds. Resume to continue from {Sizes.Words(have)}.", resumable: true, stalled);
        }

        if (file.Bytes is { } size && have < size)
        {
            throw new DownloadFailure($"The server ended {file.Name} after {Sizes.Words(have)} of {Sizes.Words(size)}. Resume to continue from there.", resumable: true);
        }
    }

    /// <summary>Only append a response that covers exactly the requested suffix of the file.</summary>
    private static long? Extent(EgressResponse response, long have)
    {
        long? length = long.TryParse(response.Header("Content-Length"), NumberStyles.None, CultureInfo.InvariantCulture, out long given) ? given : null;
        if (response.Status == 200)
        {
            return length;
        }

        if (have > 0 && response.Header("Content-Range") is { } range && range.StartsWith("bytes ", StringComparison.OrdinalIgnoreCase)
            && range[6..].Split('-', '/') is [string first, string last, string size]
            && long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out long start) && start == have
            && long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out long end) && end >= start
            && long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out long total) && end == total - 1
            && (length is null || length == total - start))
        {
            return total;
        }

        throw new DownloadFailure("The server returned an inconsistent byte range. The partial file was preserved. Resume to try again.", resumable: true);
    }

    private async Task<DownloadFile> ReceiveAsync(DownloadFile file, Stream body, long have, bool exists, Action<long, long?> progress, Func<DownloadFile, Task> remember, CancellationToken cancellationToken)
    {
        // Recheck under a single write handle. A file could have changed while the server replied.
        var part = new FileStream(file.PartPath(), exists ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.Read, Chunk, FileOptions.Asynchronous);
        await using (part.ConfigureAwait(false))
        {
            if (exists && (!file.Unchanged(file.PartPath()) || (have != 0 && part.Length != have)))
            {
                throw new DownloadFailure($"The partial file for {file.Name} changed. Move it away before resuming. It was left untouched.", resumable: true);
            }

            // Never attach a new tag to bytes from an older version, even if the host closes here.
            part.SetLength(have);
            part.Position = have;
            file = file with { CreatedByDownload = true, SavedBytes = null, SavedWriteTicks = null };
            await remember(file).ConfigureAwait(false);
            await CopyAsync(part, body, file, have, progress, cancellationToken).ConfigureAwait(false);
            return file.Bytes is null ? file with { Bytes = part.Length } : file;
        }
    }

    private static DownloadFailure Status(int status, string name) => status switch
    {
        404 or 410 => new DownloadFailure($"{name} is no longer where its source said (the server answered {status}).", resumable: false),
        401 or 403 => new DownloadFailure($"The server would not give {name} without signing in (it answered {status}); only files anyone may fetch are downloaded.", resumable: false),
        429 or >= 500 => new DownloadFailure($"The server is busy or failing (it answered {status}). Resume to try again.", resumable: true),
        _ => new DownloadFailure($"The server answered {status} for {name}.", resumable: true),
    };
}
