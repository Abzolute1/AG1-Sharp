using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>Every stream named by a receipt must have reached the host, and every chunk carries data.</summary>
public sealed class OutputStreamsTests
{
    [Fact]
    public async Task An_empty_write_neither_opens_a_stream_nor_consumes_a_sequence_number()
    {
        var sent = new List<ToolOutputChunk>();
        using var output = new OutputStreams((chunk, _) =>
        {
            sent.Add(chunk);
            return ValueTask.CompletedTask;
        });
        CancellationToken ct = TestContext.Current.CancellationToken;
        byte[] payload = new byte[ToolOutputChunk.MaxBytes + 1];
        payload[^1] = 7;

        await output.WriteAsync(ToolStreams.Diff, ReadOnlyMemory<byte>.Empty, ct);
        await output.WriteAsync(ToolStreams.Before, ReadOnlyMemory<byte>.Empty, ct);
        await output.WriteAsync(ToolStreams.Diff, payload, ct);
        await output.WriteAsync(ToolStreams.Before, ReadOnlyMemory<byte>.Empty, ct);
        await output.WriteAsync(ToolStreams.Diff, ReadOnlyMemory<byte>.Empty, ct);

        Assert.Equal([0L, 1L], sent.Select(static chunk => chunk.Seq));
        Assert.Equal([ToolOutputChunk.MaxBytes, 1], sent.Select(static chunk => chunk.Data.Length));
        Assert.Equal([ToolStreams.Diff, ToolStreams.Diff], sent.Select(static chunk => chunk.Stream), StringComparer.Ordinal);
        Assert.Equal(new StreamSummary(ToolStreams.Diff, payload.Length, Sha256Digest.Compute(payload)), Assert.Single(output.Summaries()));
    }
}
