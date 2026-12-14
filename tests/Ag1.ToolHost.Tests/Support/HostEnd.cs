using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>
/// The Host's end of the channel to a tool host, as far as these tests need it: the handshake, requests, and the
/// events and response that answer a <c>tool.execute</c>. It speaks to whatever is behind the two streams — a
/// server in this process or the native tool host inside a tier.
/// </summary>
internal sealed class HostEnd
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    private readonly Stream _toToolHost;
    private readonly Stream _fromToolHost;
    private ulong _nextId = 1;
    private ulong _nextOperation = 1;

    public HostEnd(Stream toToolHost, Stream fromToolHost)
    {
        _toToolHost = toToolHost;
        _fromToolHost = fromToolHost;
    }

    /// <summary>The interpreters and programs the command digests are bound to: those the tool host was started with.</summary>
    public IReadOnlyList<Ag1.Domain.Tools.InterpreterIdentity> Interpreters { get; set; } = ToolBench.Interpreters;

    /// <summary>Called with every output event of a running tool as it arrives.</summary>
    public Func<ToolOutputBody, Task>? OnOutput { get; set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Reads the tool host's hello, answers with the Host's hello and the acknowledgement.</summary>
    public async Task<Hello> HandshakeAsync(string role = IpcProtocol.HostRole)
    {
        Hello hello = Handshake.ReadHello(await ReceiveAsync());
        var random = new SeededRandomSource(20261116);
        await SendAsync(Handshake.CreateHello(0, role, "test-host", random));
        await SendAsync(Handshake.CreateHelloAck(0, IpcProtocol.Version, random));
        return hello;
    }

    public async Task SendAsync(Envelope envelope)
    {
        await FrameCodec.WriteFrameAsync(_toToolHost, EnvelopeCodec.Encode(envelope), Ct);
        await _toToolHost.FlushAsync(Ct);
    }

    /// <summary>The next envelope; null when the tool host has closed its end.</summary>
    public async Task<Envelope?> TryReceiveAsync() =>
        await FrameCodec.ReadFrameAsync(_fromToolHost, Ct) is { } payload ? EnvelopeCodec.Decode(payload) : null;

    public async Task<Envelope> ReceiveAsync() =>
        await TryReceiveAsync() ?? throw new InvalidOperationException("The tool host closed the channel.");

    /// <summary>Sends a request and returns its id.</summary>
    public async Task<ulong> RequestAsync<T>(string method, T body)
        where T : class
    {
        ulong id = _nextId++;
        await SendAsync(new Envelope(EnvelopeKind.Request, id, method, IpcBody.Encode(body)));
        return id;
    }

    /// <summary>Sends a request without a body and returns the response.</summary>
    public async Task<Envelope> CallAsync(string method)
    {
        ulong id = _nextId++;
        await SendAsync(new Envelope(EnvelopeKind.Request, id, method));
        Envelope response = await ReceiveAsync();
        Assert.Equal((EnvelopeKind.Response, id), (response.Kind, response.Id));
        return response;
    }

    /// <summary>The <c>tool.execute</c> body for a tool and its arguments as JSON text, with a fresh operation id.</summary>
    public ToolExecuteBody NewCall(string tool, string arguments, int timeoutMs = 120_000)
    {
        byte[] canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments));
        return new ToolExecuteBody(
            new OperationId(_nextOperation++),
            new TicketId(7),
            tool,
            Convert.ToBase64String(canonical),
            ActionDigests.ComputeArgsDigest(tool, canonical),
            Sha256Digest.Compute("action"u8),
            timeoutMs,
            ToolBench.CommandDigestOf(tool, canonical, timeoutMs, Interpreters));
    }

    /// <summary>Runs one tool to its result, collecting its output events.</summary>
    public async Task<ToolRun> ExecuteAsync(string tool, string arguments, int timeoutMs = 120_000) =>
        await CompleteAsync(await RequestAsync(ToolHostMethods.Execute, NewCall(tool, arguments, timeoutMs)));

    /// <summary>Reads the events and the response of a <c>tool.execute</c> that was sent with <paramref name="requestId"/>.</summary>
    public async Task<ToolRun> CompleteAsync(ulong requestId, Action<Envelope>? other = null)
    {
        var streams = new Dictionary<string, MemoryStream>(StringComparer.Ordinal);
        long expectedSeq = 0;
        while (true)
        {
            Envelope envelope = await ReceiveAsync();
            if (envelope.Id != requestId)
            {
                Assert.NotNull(other);
                other(envelope);
                continue;
            }

            if (envelope.Kind == EnvelopeKind.Event)
            {
                Assert.Equal(ToolHostMethods.Output, envelope.Method);
                ToolOutputBody body = IpcBody.Decode<ToolOutputBody>(envelope.Body);
                ToolOutputChunk chunk = ToolHostMessages.ReadChunk(body);
                Assert.Equal(expectedSeq++, chunk.Seq);
                if (!streams.TryGetValue(chunk.Stream, out MemoryStream? stream))
                {
                    streams[chunk.Stream] = stream = new MemoryStream();
                }

                stream.Write(chunk.Data.Span);
                if (OnOutput is not null)
                {
                    await OnOutput(body);
                }

                continue;
            }

            Assert.Equal((EnvelopeKind.Response, ToolHostMethods.Result), (envelope.Kind, envelope.Method));
            ToolHostResult result = ToolHostMessages.ReadResult(IpcBody.Decode<ToolResultBody>(envelope.Body));
            ToolReceipt receipt = ToolReceiptCodec.Decode(result.Receipt.Span);
            var collected = streams.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray(), StringComparer.Ordinal);
            Assert.All(receipt.Streams, stream => Assert.Equal((stream.Bytes, stream.Sha256), ((long)collected[stream.Name].Length, Sha256Digest.Compute(collected[stream.Name]))));
            return new ToolRun(result.Status, result.ExitCode, receipt, collected, Catalog.Render(receipt, result.ResultDigest));
        }
    }
}
