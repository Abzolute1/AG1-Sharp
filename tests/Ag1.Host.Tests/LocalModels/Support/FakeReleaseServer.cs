using System.Globalization;
using System.Text;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Tests.LocalModels.Support;

/// <summary>
/// A stand-in for GitHub's and Hugging Face's servers in place of the network: files by link, redirects, <c>Range</c> requests with
/// <c>206</c> and <c>416</c>, tags, and the faults a real download meets (a connection cut, a server that ignores the range, a file
/// changed between attempts, a transfer held until the test lets it go). Every request is remembered.
/// </summary>
internal sealed class FakeReleaseServer : IEgressClient
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Asset> _assets = new(StringComparer.Ordinal);
    private readonly List<(string Url, string? Range)> _requests = [];

    /// <summary>Every request, in order: its link and its <c>Range</c>.</summary>
    public IReadOnlyList<(string Url, string? Range)> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Serves <paramref name="content"/> at <paramref name="url"/>.</summary>
    public Asset Serve(string url, byte[] content, string? etag = "\"v1\"")
    {
        var asset = new Asset(content, etag);
        _assets[url] = asset;
        return asset;
    }

    /// <summary>Serves text at <paramref name="url"/>, such as an API's JSON.</summary>
    public Asset ServeText(string url, string text) => Serve(url, Encoding.UTF8.GetBytes(text), etag: null);

    /// <summary>Sends <paramref name="url"/> on to <paramref name="target"/> with a 302.</summary>
    public void Redirect(string url, string target) => _assets[url] = new Asset([], null) { RedirectTo = target };

    /// <summary>Answers <paramref name="url"/> with <paramref name="status"/> and no body.</summary>
    public void Fail(string url, int status) => _assets[url] = new Asset([], null) { Status = status };

    public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string url = request.Uri.AbsoluteUri;
        string? range = request.Headers.FirstOrDefault(static header => string.Equals(header.Key, "Range", StringComparison.OrdinalIgnoreCase)).Value;
        lock (_gate)
        {
            _requests.Add((url, range));
        }

        if (!_assets.TryGetValue(url, out Asset? asset))
        {
            return Task.FromResult(Answer(404, [], Stream.Null));
        }

        if (asset.RedirectTo is { } target)
        {
            return Task.FromResult(Answer(302, [new("Location", target)], Stream.Null));
        }

        if (asset.Status is { } status)
        {
            return Task.FromResult(Answer(status, [], Stream.Null));
        }

        byte[] content = asset.Content;
        long start = range is not null && !asset.IgnoreRange ? long.Parse(range["bytes=".Length..].TrimEnd('-'), CultureInfo.InvariantCulture) : 0;
        if (start >= content.Length && start > 0)
        {
            return Task.FromResult(Answer(416, [new("Content-Range", $"bytes */{content.Length}")], Stream.Null));
        }

        List<KeyValuePair<string, string>> headers = [new("Content-Length", (content.Length - start).ToString(CultureInfo.InvariantCulture))];
        if (asset.ETag is { } etag)
        {
            headers.Add(new("ETag", etag));
        }

        if (start > 0)
        {
            headers.Add(new("Content-Range", asset.RangeOverride ?? $"bytes {start}-{content.Length - 1}/{content.Length}"));
        }

        return Task.FromResult(Answer(start > 0 ? 206 : 200, headers, new AssetStream(asset, start)));
    }

    private static EgressResponse Answer(int status, List<KeyValuePair<string, string>> headers, Stream body) => new(status, headers, body, Nothing.Instance);

    /// <summary>One file the server serves, and the faults it shows.</summary>
    internal sealed class Asset(byte[] content, string? etag)
    {
        public byte[] Content { get; set; } = content;

        public string? ETag { get; set; } = etag;

        public string? RedirectTo { get; init; }

        public int? Status { get; init; }

        public string? RangeOverride { get; set; }

        /// <summary>Answers a range request with the whole file, as some servers do.</summary>
        public bool IgnoreRange { get; set; }

        /// <summary>The next transfer is cut, with an <see cref="IOException"/>, once this many bytes of the file have been sent.</summary>
        public long? CutAt { get; set; }

        /// <summary>The next transfer stops at <see cref="HoldAt"/> bytes until this completes.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public long HoldAt { get; set; }

        /// <summary>Completes when a transfer reaches <see cref="HoldAt"/>.</summary>
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The bytes sent per read.</summary>
        public int ReadSize { get; set; } = 64 * 1024;
    }

    /// <summary>The body of one transfer.</summary>
    private sealed class AssetStream(Asset asset, long start) : Stream
    {
        private long _position = start;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => asset.Content.Length;

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (asset.Hold is { } hold && _position >= asset.HoldAt)
            {
                asset.Hold = null;
                asset.Held.TrySetResult();
                await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (asset.CutAt is { } cut && _position >= cut)
            {
                asset.CutAt = null;
                throw new IOException("The connection was reset.");
            }

            long limit = Math.Min(asset.Content.Length, asset.CutAt ?? long.MaxValue);
            limit = asset.Hold is not null ? Math.Min(limit, Math.Max(asset.HoldAt, _position)) : limit;
            int count = (int)Math.Min(Math.Min(buffer.Length, asset.ReadSize), limit - _position);
            if (count <= 0)
            {
                return _position >= asset.Content.Length ? 0 : await ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }

            asset.Content.AsMemory((int)_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("The body is read asynchronously.");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();

        public void Dispose()
        {
        }
    }
}
