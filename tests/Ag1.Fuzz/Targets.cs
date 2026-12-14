using System.Buffers;
using System.IO.Pipelines;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Providers.Sse;

namespace Ag1.Fuzz;

/// <summary>
/// The fuzz targets of P5.4 contract 12 (plan revision 67, design notes C1 and C2): the SSE
/// decoder, both event mappers, the frame codec and canonical JSON; and the two P8.4 contract 3 adds, the MCP wire codec and the
/// path validator (<see cref="WireAndPathTargets"/>). Each takes one input of bytes and keeps no state, the
/// shape a coverage-guided runner such as SharpFuzz's libFuzzer entry takes. Each runs its code on the bytes and checks a
/// property of the result; a property that does not hold throws <see cref="FuzzFindingException"/>, which no target declares.
/// </summary>
public static class Targets
{
    /// <summary>The seven targets, by the name of their corpus directory under <c>fixtures/fuzz</c>.</summary>
    public static IReadOnlyList<FuzzTarget> All { get; } =
    [
        new("sse", SseAsync, typeof(SseProtocolException)),
        new("anthropic", AnthropicAsync, Declared: null),
        new("openai", OpenAiAsync, Declared: null),
        new("frames", FramesAsync, typeof(FrameProtocolException)),
        new("canonical-json", CanonicalJsonAsync, typeof(CanonicalJsonException)),
        new("mcp-wire", WireAndPathTargets.McpWireAsync, typeof(Ag1.Mcp.McpException)),
        new("paths", WireAndPathTargets.PathsAsync, Declared: null),
    ];

    /// <summary>The target named <paramref name="name"/>.</summary>
    public static FuzzTarget Named(string name) => All.Single(target => string.Equals(target.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// The SSE decoder. The bytes are decoded whole and again one byte at a time: the events and the end must be the same
    /// (AC-5.03), no event name or id holds a line break, and a retry is not negative.
    /// </summary>
    /// <exception cref="SseProtocolException">A line or an event of more than <see cref="SseDecoder.MaxEventBytes"/>.</exception>
    public static async Task SseAsync(ReadOnlyMemory<byte> data)
    {
        (List<SseEvent> whole, SseEnd wholeEnd) = await DecodeAsync(PipeReader.Create(new ReadOnlySequence<byte>(data))).ConfigureAwait(false);
        (List<SseEvent> bytewise, SseEnd bytewiseEnd) = await DecodeAsync(PipeReader.Create(new ByteAtATimeStream(data), new StreamPipeReaderOptions(bufferSize: 4096, minimumReadSize: 1))).ConfigureAwait(false);

        Require(whole.SequenceEqual(bytewise) && wholeEnd == bytewiseEnd, "the events differ when the bytes arrive one at a time");
        foreach (SseEvent one in whole)
        {
            Require(!HasLineBreak(one.Event) && !HasLineBreak(one.Id), "an event name or id holds a line break");
            Require(one.Retry is null or >= 0, "a negative retry");
        }
    }

    /// <summary>The Anthropic mapper over the decoder, as <c>ProviderStream</c> drives it: exactly one terminal event, the last.</summary>
    public static Task AnthropicAsync(ReadOnlyMemory<byte> data) => MapAsync(data, new AnthropicEvents());

    /// <summary>The OpenAI-compatible mapper over the decoder, as <c>ProviderStream</c> drives it: exactly one terminal event, the last.</summary>
    public static Task OpenAiAsync(ReadOnlyMemory<byte> data) => MapAsync(data, new OpenAiEvents());

    /// <summary>The frame codec and the envelope in it: a decoded envelope encodes and decodes again to the same id, kind and method.</summary>
    /// <exception cref="FrameProtocolException">The bytes are not one well-formed frame of a well-formed envelope.</exception>
    public static Task FramesAsync(ReadOnlyMemory<byte> data)
    {
        Envelope envelope = EnvelopeCodec.DecodeFrame(data.Span);
        Envelope again = EnvelopeCodec.DecodeFrame(EnvelopeCodec.EncodeFrame(envelope));
        Require(
            envelope.Id == again.Id && envelope.Kind == again.Kind && string.Equals(envelope.Method, again.Method, StringComparison.Ordinal),
            "an envelope does not survive its own encoding");
        return Task.CompletedTask;
    }

    /// <summary>Canonical JSON: the output is canonical, and canonicalizing it again gives the same bytes.</summary>
    /// <exception cref="CanonicalJsonException">The bytes are not JSON that AG1-CJ1 accepts.</exception>
    public static Task CanonicalJsonAsync(ReadOnlyMemory<byte> data)
    {
        byte[] canonical = CanonicalJson.Canonicalize(data.Span);
        Require(CanonicalJson.IsCanonical(canonical), "the output is not canonical");
        Require(CanonicalJson.Canonicalize(canonical).AsSpan().SequenceEqual(canonical), "canonicalizing twice changes the bytes");
        return Task.CompletedTask;
    }

    private static async Task MapAsync(ReadOnlyMemory<byte> data, IEventMapper mapper)
    {
        var output = new List<ModelEvent>();
        try
        {
            bool ended = false;
            await foreach (SseEvent one in new SseDecoder().ReadAsync(PipeReader.Create(new ReadOnlySequence<byte>(data)), CancellationToken.None).ConfigureAwait(false))
            {
                mapper.Map(one, output);
                if (mapper.Ended)
                {
                    ended = true;
                    break;
                }
            }

            if (!ended)
            {
                mapper.End(output);
            }
        }
        catch (SseProtocolException)
        {
            mapper.Fail(output, ErrorCodes.SseProtocol);
        }

        Require(mapper.Ended, "the mapper did not end");
        Require(output.Count(static one => one is Stop or Error) == 1 && output[^1] is Stop or Error, "not exactly one terminal event, last");
    }

    private static async Task<(List<SseEvent> Events, SseEnd End)> DecodeAsync(PipeReader reader)
    {
        var decoder = new SseDecoder();
        var events = new List<SseEvent>();
        await foreach (SseEvent one in decoder.ReadAsync(reader, CancellationToken.None).ConfigureAwait(false))
        {
            events.Add(one);
        }

        await reader.CompleteAsync().ConfigureAwait(false);
        return (events, decoder.End);
    }

    private static bool HasLineBreak(string? text) => text is not null && text.AsSpan().IndexOfAny('\r', '\n') >= 0;

    private static void Require(bool holds, string property)
    {
        if (!holds)
        {
            throw new FuzzFindingException(property);
        }
    }

    /// <summary>A stream that gives its bytes one at a time.</summary>
    private sealed class ByteAtATimeStream(ReadOnlyMemory<byte> data) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_position == data.Length || buffer.IsEmpty)
            {
                return 0;
            }

            buffer[0] = data.Span[_position++];
            return 1;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
