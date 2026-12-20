using System.Security.Cryptography;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.ToolHost.Execution;

/// <summary>
/// The output streams of one tool run (design spec §7.5 <c>tool.output</c>). Content is cut into chunks of
/// at most 64 KiB and sent as it is written; each stream's length and digest are kept for the receipt. A write
/// completes only when the Host has taken the chunk, so a slow Host slows the tool down.
/// </summary>
internal sealed class OutputStreams : IDisposable
{
    private readonly Func<ToolOutputChunk, CancellationToken, ValueTask> _send;
    private readonly List<(string Name, IncrementalHash Hash)> _streams = [];
    private readonly Dictionary<string, long> _bytes = new(StringComparer.Ordinal);
    private long _seq;

    public OutputStreams(Func<ToolOutputChunk, CancellationToken, ValueTask> send) => _send = send;

    /// <summary>Appends <paramref name="content"/> to the stream called <paramref name="stream"/>.</summary>
    public async ValueTask WriteAsync(string stream, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        // A receipt accounts for streams the host actually received. A zero-length write
        // sends no chunk, so it must not create a stream (empty diff, empty before-image).
        if (content.IsEmpty)
        {
            return;
        }

        IncrementalHash hash = HashOf(stream);
        for (int offset = 0; offset < content.Length; offset += ToolOutputChunk.MaxBytes)
        {
            ReadOnlyMemory<byte> chunk = content.Slice(offset, Math.Min(ToolOutputChunk.MaxBytes, content.Length - offset));
            hash.AppendData(chunk.Span);
            _bytes[stream] += chunk.Length;
            await _send(new ToolOutputChunk(stream, chunk, _seq++), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The length and digest of every stream written, in the order they were first written to.</summary>
    public IReadOnlyList<StreamSummary> Summaries()
    {
        var summaries = new List<StreamSummary>(_streams.Count);
        Span<byte> digest = stackalloc byte[Sha256Digest.ByteLength];
        foreach ((string name, IncrementalHash hash) in _streams)
        {
            hash.GetCurrentHash(digest);
            summaries.Add(new StreamSummary(name, _bytes[name], new Sha256Digest(digest)));
        }

        return summaries;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach ((_, IncrementalHash hash) in _streams)
        {
            hash.Dispose();
        }

        _streams.Clear();
    }

    private IncrementalHash HashOf(string stream)
    {
        foreach ((string name, IncrementalHash existing) in _streams)
        {
            if (string.Equals(name, stream, StringComparison.Ordinal))
            {
                return existing;
            }
        }

        var created = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        _streams.Add((stream, created));
        _bytes[stream] = 0;
        return created;
    }
}
