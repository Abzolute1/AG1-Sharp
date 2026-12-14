using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Host.Egress;
using Ag1.Host.Tests.ToolHosts.Support;
using Ag1.Host.ToolHosts;
using Ag1.Testing;
using Ag1.Tools.Data;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// Design spec §7.5, "ToolHost → Host methods" (revisions 7 and 8), the Host's side: while a call runs, a tool
/// host's <c>egress.fetch</c> goes to the egress service with the session and the tier of that tool host, and the
/// answer comes back on the same channel; an <c>egress.cancel</c> is passed on; the call goes on to its result
/// although the tool host's request has the number of the Host's. Without an egress service every request is
/// refused, and the channel stays open.
/// </summary>
public sealed class ToolHostEgressTests
{
    private static readonly SessionId Session = new(0x5e55);
    private static readonly OperationId Operation = new(0x0b);

    [Fact]
    public async Task A_fetch_during_a_call_goes_to_the_egress_service_and_its_answer_comes_back_on_the_channel()
    {
        var handler = new RecordingEgressHandler();
        var launcher = new PipedLauncher();
        await using ToolHostConnection connection = await StartAsync(launcher, ContainmentTier.WriteNet, handler);
        PipedProcess toolHost = launcher.Process!;

        Task<ToolHostResult> call = connection.ExecuteAsync(Call(ContainmentTier.WriteNet), new DiscardingSink(), TestContext.Current.CancellationToken);
        Envelope execute = await toolHost.ReceiveAsync();
        await toolHost.SendAsync(Fetch(execute.Id));
        Envelope answer = await toolHost.ReceiveAsync();
        await toolHost.SendAsync(new Envelope(EnvelopeKind.Event, execute.Id, EgressMethods.Cancel, IpcBody.Encode(new EgressCancelBody(execute.Id))));
        await toolHost.SendAsync(Result(execute.Id));
        ToolHostResult result = await call;

        Assert.Equal((EnvelopeKind.Response, execute.Id, 204), (answer.Kind, answer.Id, IpcBody.Decode<EgressFetchResultBody>(answer.Body).Status));
        Assert.Equal(ToolStatus.Succeeded, result.Status);
        (EgressCaller caller, ulong requestId) = Assert.Single(handler.Fetches);
        Assert.Equal((Session, ContainmentTier.WriteNet, execute.Id), (caller.Session, caller.Tier, requestId));
        (EgressCaller cancelledBy, ulong cancelled) = Assert.Single(handler.Cancels);
        Assert.Equal((caller, execute.Id), (cancelledBy, cancelled));
    }

    [Theory]
    [InlineData(ContainmentTier.WriteNet, "AG1-EGR-001")]
    [InlineData(ContainmentTier.Write, "AG1-IPC-005")]
    [InlineData(ContainmentTier.ReadOnly, "AG1-IPC-005")]
    public async Task Without_an_egress_service_a_fetch_is_refused_and_the_call_goes_on(ContainmentTier tier, string code)
    {
        var launcher = new PipedLauncher();
        await using ToolHostConnection connection = await StartAsync(launcher, tier, egress: null);
        PipedProcess toolHost = launcher.Process!;

        Task<ToolHostResult> call = connection.ExecuteAsync(Call(tier), new DiscardingSink(), TestContext.Current.CancellationToken);
        Envelope execute = await toolHost.ReceiveAsync();
        await toolHost.SendAsync(Fetch(execute.Id));
        await toolHost.SendAsync(new Envelope(EnvelopeKind.Event, execute.Id, EgressMethods.Cancel, IpcBody.Encode(new EgressCancelBody(execute.Id))));
        Envelope refusal = await toolHost.ReceiveAsync();
        await toolHost.SendAsync(Result(execute.Id));

        Assert.Equal((EnvelopeKind.Error, execute.Id, code), (refusal.Kind, refusal.Id, IpcBody.Decode<ErrorBody>(refusal.Body).Code));
        Assert.Equal(ToolStatus.Succeeded, (await call).Status);
        Assert.False(connection.HasExited);
    }

    private static async Task<ToolHostConnection> StartAsync(PipedLauncher launcher, ContainmentTier tier, IEgressHandler? egress)
    {
        var request = new LaunchRequest(tier, new WorkspaceId(0x3), Session, "ag1s-toolhost.exe", [], 60_000);
        Task<ToolHostConnection> starting = ToolHostConnection.StartAsync(launcher, request, new SeededRandomSource(3), TimeProvider.System, "test-host", egress, TestContext.Current.CancellationToken);
        await launcher.Process!.HandshakeAsync();
        return await starting;
    }

    private static ToolHostCall Call(ContainmentTier tier)
    {
        byte[] arguments = """{"url":"https://example.com/"}"""u8.ToArray();
        return new ToolHostCall(Session, new WorkspaceId(0x3), tier, Operation, new TicketId(0x7), "egress_probe", arguments, ActionDigests.ComputeArgsDigest("egress_probe", arguments), Sha256Digest.Compute("action"u8), 30_000);
    }

    private static Envelope Fetch(ulong id) =>
        new(EnvelopeKind.Request, id, EgressMethods.Fetch, IpcBody.Encode(new EgressFetchBody(Operation, "GET", "https://example.com/", [], 1024)));

    private static Envelope Result(ulong id)
    {
        var receipt = new ToolReceipt("egress_probe", EffectCertainty.None, null, null, [], ToolJson.EmptyObject);
        return new Envelope(EnvelopeKind.Response, id, ToolHostMethods.Result, IpcBody.Encode(ToolHostMessages.ToBody(Operation, ToolStatus.Succeeded, null, ToolReceiptCodec.Encode(receipt))));
    }
}
