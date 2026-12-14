using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.EgressProbeHost;
using Ag1.ToolHost.Server;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Server;

/// <summary>
/// Design spec §7.5, "ToolHost → Host methods" (revisions 7 and 8), the tool host's side: a tool asks the Host
/// for a request with <c>egress.fetch</c> under an id of the tool host's own; the response and the chunks of its
/// body come back under that id and reach the tool whole and checked; a refusal reaches it as its code; a cancel
/// is passed on; and a frame that does not fit is a violation of the protocol.
/// </summary>
public sealed class EgressChannelTests : IDisposable
{
    private const string Fetch = """{"headers":[{"name":"Accept","value":"text/html"}],"maxBytes":200000,"url":"https://example.com/a"}""";

    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_fetch_names_the_calls_operation_and_its_answer_reaches_the_tool_whole_under_the_tool_hosts_own_id()
    {
        await using var toolHost = new InProcessToolHost(_bench, more: new EgressProbeTool());
        await toolHost.Host.HandshakeAsync();
        var call = toolHost.Host.NewCall(EgressProbeTool.ToolName, Fetch);
        ulong execute = await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call);

        Envelope request = await toolHost.Host.ReceiveAsync();
        Assert.Equal((EnvelopeKind.Request, EgressMethods.Fetch), (request.Kind, request.Method));
        EgressFetchBody fetch = IpcBody.Decode<EgressFetchBody>(request.Body);
        Assert.Equal((call.OpId, "GET", "https://example.com/a", 200_000, null), (fetch.OperationId, fetch.Method, fetch.Target, fetch.MaxResponseBytes, fetch.Body));
        Assert.Equal([new EgressHeaderBody("Accept", "text/html")], fetch.Headers);

        // The tool host's first request has the number the Host's first request has: the two spaces are apart.
        Assert.Equal(execute, request.Id);
        byte[] body = Encoding.UTF8.GetBytes(new string('p', 70_000));
        await AnswerAsync(toolHost.Host, request.Id, body);
        ToolRun run = await toolHost.Host.CompleteAsync(execute);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal((200, 70_000, Sha256Digest.Compute(body).ToString(), false), (Int(run, "status"), Int(run, "bytes"), run.Receipt.Data.GetProperty("sha256").GetString(), run.Receipt.Data.GetProperty("truncated").GetBoolean()));
        Assert.Equal(body[..EgressProbeTool.ShownBytes], run.Receipt.Data.GetProperty("shown").GetBytesFromBase64());
    }

    [Fact]
    public async Task A_refusal_reaches_the_tool_as_its_code()
    {
        await using var toolHost = new InProcessToolHost(_bench, more: new EgressProbeTool());
        await toolHost.Host.HandshakeAsync();
        ulong execute = await toolHost.Host.RequestAsync(ToolHostMethods.Execute, toolHost.Host.NewCall(EgressProbeTool.ToolName, Fetch));

        Envelope request = await toolHost.Host.ReceiveAsync();
        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Error, request.Id, EgressMethods.Fetch, IpcBody.Encode(new ErrorBody(ErrorCodes.EgressPrivateAddress.Value, "refused"))));
        ToolRun run = await toolHost.Host.CompleteAsync(execute);

        Assert.Equal((ToolStatus.Failed, ErrorCodes.EgressPrivateAddress.Value), (run.Status, run.ErrorCode));
        Assert.Equal(ErrorClass.Policy, run.Receipt.Error!.Class);
    }

    [Fact]
    public async Task Cancelling_the_call_passes_a_cancel_of_the_fetch_on_and_the_tool_ends_cancelled()
    {
        await using var toolHost = new InProcessToolHost(_bench, more: new EgressProbeTool());
        await toolHost.Host.HandshakeAsync();
        var call = toolHost.Host.NewCall(EgressProbeTool.ToolName, Fetch);
        ulong execute = await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call);
        Envelope request = await toolHost.Host.ReceiveAsync();

        ulong cancel = await toolHost.Host.RequestAsync(ToolHostMethods.Cancel, new ToolCancelBody(call.OpId));

        // The egress request and the call have the same number in their two spaces, so the frames are told apart
        // by kind and method: the cancel of the fetch, the answer to tool.cancel, and the call's result.
        var seen = new List<Envelope>();
        while (!seen.Exists(static envelope => string.Equals(envelope.Method, ToolHostMethods.Result, StringComparison.Ordinal)) || seen.Count < 3)
        {
            seen.Add(await toolHost.Host.ReceiveAsync());
        }

        Envelope cancelled = Assert.Single(seen, static envelope => envelope.Kind == EnvelopeKind.Event);
        Assert.Equal((EgressMethods.Cancel, request.Id), (cancelled.Method, IpcBody.Decode<EgressCancelBody>(cancelled.Body).RequestId));
        Assert.Single(seen, envelope => envelope.Kind == EnvelopeKind.Response && envelope.Id == cancel && !string.Equals(envelope.Method, ToolHostMethods.Result, StringComparison.Ordinal));
        Envelope result = Assert.Single(seen, static envelope => string.Equals(envelope.Method, ToolHostMethods.Result, StringComparison.Ordinal));
        Assert.Equal((execute, ToolStatus.Cancelled), (result.Id, ToolHostMessages.ReadResult(IpcBody.Decode<ToolResultBody>(result.Body)).Status));
    }

    [Fact]
    public async Task An_answer_no_request_waits_for_is_dropped_and_the_channel_goes_on()
    {
        await using var toolHost = new InProcessToolHost(_bench, more: new EgressProbeTool());
        await toolHost.Host.HandshakeAsync();

        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Response, 99, EgressMethods.Fetch, IpcBody.Encode(new EgressFetchResultBody(200, [], 0, Sha256Digest.Compute([]), false))));
        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Error, 98, EgressMethods.Fetch, IpcBody.Encode(new ErrorBody(ErrorCodes.EgressTransferFailed.Value, "late"))));
        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Event, 97, EgressMethods.Chunk, IpcBody.Encode(EgressMessages.ToChunk(97, 0, "x"u8))));
        Envelope pong = await toolHost.Host.CallAsync(ToolHostMethods.Ping);

        Assert.Equal(ToolHostMethods.Pong, pong.Method);
    }

    [Theory]
    [InlineData("out of order")]
    [InlineData("too long")]
    [InlineData("wrong digest")]
    public async Task A_body_that_does_not_fit_its_response_ends_the_tool_host(string fault)
    {
        await using var toolHost = new InProcessToolHost(_bench, more: new EgressProbeTool());
        await toolHost.Host.HandshakeAsync();
        await toolHost.Host.RequestAsync(ToolHostMethods.Execute, toolHost.Host.NewCall(EgressProbeTool.ToolName, Fetch));
        Envelope request = await toolHost.Host.ReceiveAsync();
        byte[] body = "abcdef"u8.ToArray();
        Sha256Digest named = string.Equals(fault, "wrong digest", StringComparison.Ordinal) ? Sha256Digest.Compute("other"u8) : Sha256Digest.Compute(body);

        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Response, request.Id, EgressMethods.Fetch, IpcBody.Encode(new EgressFetchResultBody(200, [], body.Length, named, false))));
        await toolHost.Host.SendAsync(Chunk(request.Id, string.Equals(fault, "out of order", StringComparison.Ordinal) ? 1 : 0, string.Equals(fault, "too long", StringComparison.Ordinal) ? "abcdefg"u8.ToArray() : body));

        Assert.Equal(ToolHostServer.ExitProtocol, await toolHost.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    [Fact]
    public async Task Without_a_channel_the_tool_cannot_reach_the_network()
    {
        ToolRun run = await _bench.RunAsync(EgressProbeTool.ToolName, Fetch, more: new EgressProbeTool());

        Assert.Equal((ToolStatus.Failed, ErrorCodes.EgressNotInOperation.Value), (run.Status, run.ErrorCode));
    }

    private static int Int(ToolRun run, string name) => run.Receipt.Data.GetProperty(name).GetInt32();

    private static Envelope Chunk(ulong id, long seq, ReadOnlySpan<byte> data) =>
        new(EnvelopeKind.Event, id, EgressMethods.Chunk, IpcBody.Encode(EgressMessages.ToChunk(id, seq, data)));

    /// <summary>Answers a fetch as the Host does: the response, then the body in chunks of at most 64 KiB.</summary>
    private static async Task AnswerAsync(HostEnd host, ulong id, byte[] body)
    {
        await host.SendAsync(new Envelope(EnvelopeKind.Response, id, EgressMethods.Fetch, IpcBody.Encode(new EgressFetchResultBody(200, [], body.Length, Sha256Digest.Compute(body), false))));
        long seq = 0;
        for (int offset = 0; offset < body.Length; offset += EgressMessages.MaxChunkBytes)
        {
            await host.SendAsync(Chunk(id, seq++, body.AsSpan(offset, Math.Min(EgressMessages.MaxChunkBytes, body.Length - offset))));
        }
    }
}
