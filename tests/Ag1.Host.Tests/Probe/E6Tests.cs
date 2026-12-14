using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Probe.Support;

namespace Ag1.Host.Tests.Probe;

/// <summary>
/// Probe E6 (design spec AC-2.20; Â§7.6 and Â§7.5, revision 8), through the real Kernel, Host, launcher and tiers
/// with the probe-only tool: the same request from T1, from T2, from a tainted session, outside an operation, and
/// for an origin the approver did not see, each refused with its own error. From T1 and T2 the method is not
/// available (<c>AG1-IPC-005</c>); a tainted session's call asks again, with the reason <c>TaintedEgress</c>
/// (rule F-2, decision A3); outside an operation it is <c>EgressNotInOperation</c>; for an origin that was not
/// shown it is <c>EgressOutsideOperation</c>. Nothing of it is resolved or sent.
/// </summary>
public sealed class E6Tests
{
    private const string Url = "https://example.com/";

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task From_a_tool_host_of_another_tier_the_method_is_not_available(ContainmentTier tier)
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync(new EgressProbeCatalog(tier));

        await bench.RunAsync(Url);

        // Refused before anything is recorded: no request was asked of the network.
        Assert.Equal("AG1-IPC-005", Assert.Single(await bench.EventsAsync<OpFailed>()).ErrorCode);
        Assert.Empty(await bench.EventsAsync<EgressRequested>());
        NothingResolvedOrSent(bench);
    }

    [Fact]
    public async Task In_a_tainted_session_the_next_call_asks_again_because_of_the_taint()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync();
        bench.Resolver.Answer("example.com", EgressBench.Public);
        bench.Decide = static shown => shown.Reasons.Contains(AskReason.TaintedEgress) ? ApprovalDecision.Deny : ApprovalDecision.Approve;

        await bench.RunAsync(Url, Url);

        // The first call tainted the session; the second was asked about for that reason, and refused.
        Assert.Single(await bench.EventsAsync<EgressCompleted>());
        Assert.Single(await bench.EventsAsync<SessionTainted>());
        Assert.Equal(2, bench.Asked.Count);
        Assert.DoesNotContain(AskReason.TaintedEgress, bench.Asked[0].Reasons);
        Assert.Contains(AskReason.TaintedEgress, bench.Asked[1].Reasons);
        Assert.Equal("UserDenied", Assert.Single(await bench.EventsAsync<OpDenied>()).Reason);
        Assert.Single(await bench.EventsAsync<EgressRequested>());
        Assert.Single(bench.Server.Requests);
    }

    [Fact]
    public async Task Outside_an_operation_that_may_reach_the_network_the_request_is_refused()
    {
        // A T3 operation for which the Kernel opens no gate, because its entry has no egress path.
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync(new EgressProbeCatalog(egress: false));

        await bench.RunAsync(Url);

        Assert.Equal("AG1-EGR-001", Assert.Single(await bench.EventsAsync<OpFailed>()).ErrorCode);
        Assert.Empty(await bench.EventsAsync<EgressRequested>());
        NothingResolvedOrSent(bench);
    }

    [Fact]
    public async Task For_an_origin_the_approver_did_not_see_the_request_is_refused_and_recorded()
    {
        await using EgressProbeBench bench = await EgressProbeBench.StartAsync(new EgressProbeCatalog(shown: "https://example.org"));
        bench.Resolver.Answer("example.com", EgressBench.Public);

        await bench.RunAsync(Url);

        OnlyShown(bench, "https://example.org");
        EgressRequested requested = Assert.Single(await bench.EventsAsync<EgressRequested>());
        Assert.Equal("https://example.com", requested.Origin);
        Assert.Equal("EgressOutsideOperation", Assert.Single(await bench.EventsAsync<EgressDenied>()).Reason);
        Assert.Equal("AG1-EGR-002", Assert.Single(await bench.EventsAsync<OpFailed>()).ErrorCode);
        NothingResolvedOrSent(bench);
    }

    /// <summary>The one question showed <paramref name="origin"/> as the call's only destination.</summary>
    private static void OnlyShown(EgressProbeBench bench, string origin)
    {
        Contracts.Ipc.ApprovalRequestedBody asked = Assert.Single(bench.Asked);
        Assert.Equal([origin], asked.Fields.Where(static field => string.Equals(field.Label, "Network destination", StringComparison.Ordinal)).Select(static field => field.Value), StringComparer.Ordinal);
    }

    private static void NothingResolvedOrSent(EgressProbeBench bench)
    {
        Assert.Empty(bench.Resolver.Asked);
        Assert.Empty(bench.Connector.Connected);
        Assert.Empty(bench.Server.Requests);
    }
}
