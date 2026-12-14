using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Egress.Support;

namespace Ag1.Host.Tests.Egress;

/// <summary>
/// Design spec §7.6 ("What is journaled", "Order of the checks") and §7.5 ("When the operation ends",
/// <c>egress.cancel</c>): a request that fails after it was recorded is recorded as failed, with the connection's
/// or the transfer's code; closing the gate stops every request still under way and returns only once each is
/// recorded; a cancel stops one request.
/// </summary>
public sealed class EgressStopTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connection_that_does_not_come_about_is_recorded_as_failed_to_connect()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Connector.Refuse = true;
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressConnectFailed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        }

        Assert.Equal("failed 1 " + ErrorCodes.EgressConnectFailed.Value, bench.Ledger.Lines[^1]);
        Assert.Single(bench.Connector.Connected);
    }

    [Fact]
    public async Task An_answer_that_breaks_off_is_recorded_as_a_failed_transfer()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        byte[] whole = LoopbackHttpServer.Ok(new string('x', 1000));
        bench.Server.Response = whole[..^500];
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressTransferFailed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        }

        Assert.Equal("failed 1 " + ErrorCodes.EgressTransferFailed.Value, bench.Ledger.Lines[^1]);
    }

    [Fact]
    public async Task An_answer_that_is_not_http_is_recorded_as_a_failed_transfer()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Server.Response = "SSH-2.0-not-http\r\n\r\n"u8.ToArray();
        await using (bench.Open())
        {
            Assert.Equal(ErrorCodes.EgressTransferFailed.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/")))));
        }

        Assert.Equal("failed 1 " + ErrorCodes.EgressTransferFailed.Value, bench.Ledger.Lines[^1]);
    }

    [Fact]
    public async Task Closing_the_gate_stops_the_requests_under_way_and_ends_only_once_each_is_recorded()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public).Answer("example.com", EgressBench.Public);
        var never = new TaskCompletionSource();
        bench.Server.HoldAnswer = never.Task;
        IAsyncDisposable gate = bench.Open();

        Task<IReadOnlyList<Envelope>> first = bench.SendAsync(bench.Fetch("https://example.com/a"), requestId: 1);
        Task<IReadOnlyList<Envelope>> second = bench.SendAsync(bench.Fetch("https://example.com/b"), requestId: 2);
        await bench.Server.ReadAtLeastAsync(2).WaitAsync(Ct);
        await gate.DisposeAsync();

        // Both ends were recorded before the closing returned, and each tool host request was told.
        Assert.Equal(2, bench.Ledger.Lines.Count(static line => string.Equals(line, "failed 1 AG1-EGR-010", StringComparison.Ordinal) || string.Equals(line, "failed 2 AG1-EGR-010", StringComparison.Ordinal)));
        Assert.Equal(ErrorCodes.EgressTransferFailed.Value, EgressBench.Code(Assert.Single(await first)));
        Assert.Equal(ErrorCodes.EgressTransferFailed.Value, EgressBench.Code(Assert.Single(await second)));

        // A gate closed twice is closed once.
        await gate.DisposeAsync();
        Assert.Equal(4, bench.Ledger.Lines.Count);
    }

    [Fact]
    public async Task A_cancel_stops_its_request_and_no_other()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        var release = new TaskCompletionSource();
        bench.Server.HoldAnswer = release.Task;
        await using (bench.Open())
        {
            Task<IReadOnlyList<Envelope>> running = bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 7);
            await bench.Server.ReadAtLeastAsync(1).WaitAsync(Ct);
            bench.Cancel(99);
            bench.Cancel(7);

            Assert.Equal(ErrorCodes.EgressTransferFailed.Value, EgressBench.Code(Assert.Single(await running)));
            release.SetResult();
        }

        Assert.Equal(["requested 1 GET https://example.com body:0", "failed 1 AG1-EGR-010"], bench.Ledger.Lines, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_request_id_already_under_way_is_refused_as_malformed()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        var release = new TaskCompletionSource();
        bench.Server.HoldAnswer = release.Task;
        await using (bench.Open())
        {
            Task<IReadOnlyList<Envelope>> running = bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 3);
            await bench.Server.ReadAtLeastAsync(1).WaitAsync(Ct);

            Assert.Equal(ErrorCodes.EgressRequestInvalid.Value, EgressBench.Code(Assert.Single(await bench.SendAsync(bench.Fetch("https://example.com/"), requestId: 3))));
            release.SetResult();
            Assert.Equal(EnvelopeKind.Response, (await running)[0].Kind);
        }

        Assert.Single(bench.Ledger.Lines, static line => line.StartsWith("requested", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_gate_cannot_be_opened_twice_for_one_operation()
    {
        await using EgressBench bench = await EgressBench.CreateAsync();
        await using IAsyncDisposable gate = bench.Open();

        Assert.Throws<InvalidOperationException>(() => bench.Open());
    }
}
