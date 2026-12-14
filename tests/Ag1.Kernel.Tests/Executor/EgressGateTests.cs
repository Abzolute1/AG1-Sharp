using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The kernel's side of Host-mediated egress (design spec §7.6, "Authority" and "Component"; §7.5 "When the
/// operation ends"): the gate is open for an operation of a T3 tool with an egress path exactly while its call
/// runs, with the origins its approver was shown; what the Host records goes to the session's own stream between
/// the start and the outcome; and every request still open is recorded before the outcome is.
/// </summary>
public sealed class EgressGateTests
{
    private const string Origin = "https://example.com";
    private const string Fetch = """{"url":"https://example.com/a"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<KernelBench> BenchAsync(RecordingEgressGate? gate, params IReadOnlyList<Contracts.Model.ModelEvent>[] responses)
    {
        KernelBench bench = await KernelBench.CreateAsync(responses);
        bench.Catalog = new EgressCatalog(ToolCatalog.CreateDefault());
        bench.Egress = gate;
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet] };
        return bench;
    }

    [Fact]
    public async Task The_gate_is_open_while_the_call_runs_and_what_it_records_lies_between_start_and_outcome()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(gate, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        bool openDuringCall = false;
        bench.Tools.On(EgressCatalog.Fetch, async call =>
        {
            openDuringCall = gate.IsOpen;
            int first = await gate.RequestAsync(Origin);
            await gate.CompleteAsync(first, Origin);
            await gate.RequestAsync(Origin);
            return ScriptedToolHost.Succeeded(call, "{}");
        });
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("fetch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpStarted>().Single().OperationId;
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.True(openDuringCall);
        Assert.Equal((false, 1), (gate.IsOpen, gate.Closed));
        Assert.Equal(new EgressGrant(session.SessionId, operation, [Origin], Authorized: true, Listed: []), Assert.Single(gate.Grants));

        // Between the start and the outcome: the two requests, the taint of the completed one, and the closing
        // of the open one, which the gate recorded before the executor recorded the outcome.
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int started = types.ToList().IndexOf(EventTypes.OpStarted);
        Assert.Equal(
            [EventTypes.OpStarted, EventTypes.EgressRequested, EventTypes.EgressCompleted, EventTypes.SessionTainted, EventTypes.EgressRequested, EventTypes.EgressFailed, EventTypes.OpSucceeded],
            types.Skip(started).Take(7),
            StringComparer.Ordinal);
        Assert.Equal(new SessionTainted("web:" + Origin, operation), events.OfType<SessionTainted>().Single());
        Assert.Equal([1, 2], events.OfType<EgressRequested>().Select(static requested => requested.RequestSeq));

        IReadOnlyList<EgressRow> rows = await bench.Reader.ListEgressAsync(Ct);
        Assert.Equal([EgressState.Completed, EgressState.Failed], rows.Select(static row => row.State));
        Assert.Equal(RecordingEgressGate.Stopped, rows[1].Reason);
        Assert.True((await session.DescribeAsync()).Tainted);
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task The_approver_is_shown_every_origin_the_call_may_reach_after_the_tools_own_fields()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(gate, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("fetch it", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(["URL", ToolCallRunner.NetworkDestinationLabel], view.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal(Origin, view.Fields[^1].Value);
        Assert.Equal((ContainmentTier.WriteNet, ToolEffect.Network, AskReason.NetworkTier), (view.Tier, view.Effect, view.Reasons[0]));
    }

    [Fact]
    public async Task A_tool_without_an_egress_path_opens_no_gate_and_shows_no_destination()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(
            gate,
            ModelScript.Call(("c1", "write", """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""")),
            ModelScript.Say("Done."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it", Ct);

        Assert.Empty(gate.Grants);
        Assert.DoesNotContain(Assert.Single(bench.Presenter.Shown).Fields, static field => string.Equals(field.Label, ToolCallRunner.NetworkDestinationLabel, StringComparison.Ordinal));
        Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
    }

    [Fact]
    public async Task Without_a_gate_the_call_runs_and_nothing_can_be_recorded_for_it()
    {
        await using KernelBench bench = await BenchAsync(gate: null, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("fetch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Single(events.OfType<OpSucceeded>());
        Assert.Empty(events.OfType<EgressRequested>());
        Assert.False((await session.DescribeAsync()).Tainted);
    }

    [Fact]
    public async Task With_nobody_to_ask_the_call_is_denied_before_it_starts_and_no_gate_is_opened()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(gate, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        bench.Presenter.IsAttached = false;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("fetch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(nameof(DenyReason.Headless), events.OfType<OpDenied>().Single().Reason);
        Assert.Empty(events.OfType<OpStarted>());
        Assert.Empty(gate.Grants);
        Assert.Empty(bench.Tools.Calls);
    }

    [Fact]
    public async Task A_cancelled_call_closes_its_gate_before_the_cancellation_is_recorded()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(gate, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.On(EgressCatalog.Fetch, async call =>
        {
            await gate.RequestAsync(Origin);
            running.TrySetResult();
            await Testing.Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("fetch it", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        session.CancelTurn();
        TurnResult result = await turn;

        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        int failed = types.ToList().IndexOf(EventTypes.EgressFailed);
        Assert.Equal(TurnOutcome.Cancelled, result.Outcome);
        Assert.Equal(EventTypes.OpCancelled, types[failed + 1]);
        Assert.Equal((false, 1), (gate.IsOpen, gate.Closed));
        Assert.Equal(EffectCertainty.Unknown, (await bench.EventsAsync(session.SessionId)).OfType<OpCancelled>().Single().Effect);
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task Requests_made_at_once_are_numbered_without_a_gap_in_the_order_they_were_recorded()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(gate, ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)), ModelScript.Say("Done."));
        bench.Tools.On(EgressCatalog.Fetch, async call =>
        {
            int[] seqs = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => gate.RequestAsync(Origin)));
            await Task.WhenAll(seqs.Select(seq => gate.CompleteAsync(seq, Origin)));
            return ScriptedToolHost.Succeeded(call, "{}");
        });
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("fetch it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal([1, 2, 3, 4], events.OfType<EgressRequested>().Select(static requested => requested.RequestSeq));
        Assert.Equal(4, events.OfType<EgressCompleted>().Count());
        Assert.Equal(4, events.OfType<SessionTainted>().Count());
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task The_grant_carries_the_egress_list_of_the_turns_policy_and_a_change_counts_from_the_next_turn()
    {
        var gate = new RecordingEgressGate();
        await using KernelBench bench = await BenchAsync(
            gate,
            ModelScript.Call(("c1", EgressCatalog.Fetch, Fetch)),
            ModelScript.Say("Done."),
            ModelScript.Call(("c2", EgressCatalog.Fetch, Fetch)),
            ModelScript.Say("Done."));
        bench.Presenter.Approve().Approve();
        await PolicyStore.AddEgressAsync(bench.Writer, bench.Reader, bench.Journal.Ids, EgressAllowEntry.Create("example.com"), Ct);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("fetch it", Ct);
        await PolicyStore.AddEgressAsync(bench.Writer, bench.Reader, bench.Journal.Ids, EgressAllowEntry.Create("*.example.org"), Ct);
        await session.PromptAsync("fetch it again", Ct);

        Assert.Equal(2, gate.Grants.Count);
        Assert.Equal([EgressAllowEntry.Create("example.com")], gate.Grants[0].Listed);
        Assert.Equal([EgressAllowEntry.Create("*.example.org"), EgressAllowEntry.Create("example.com")], gate.Grants[1].Listed);
    }

    [Fact]
    public void An_egress_grant_is_equal_to_another_with_the_same_origins()
    {
        var operation = new OperationId(7);
        var session = new SessionId(8);

        EgressAllowEntry[] listed = [EgressAllowEntry.Create("example.com")];
        var grant = new EgressGrant(session, operation, [Origin], Authorized: true, listed);

        Assert.Equal(grant, new EgressGrant(session, operation, [Origin], Authorized: true, [EgressAllowEntry.Create("example.com")]));
        Assert.NotEqual(grant, new EgressGrant(session, operation, ["https://example.org"], Authorized: true, listed));
        Assert.NotEqual(grant, new EgressGrant(session, operation, [Origin], Authorized: false, listed));
        Assert.NotEqual(grant, new EgressGrant(session, operation, [Origin], Authorized: true, []));
        Assert.Equal(grant.GetHashCode(), new EgressGrant(session, operation, [Origin], Authorized: true, listed).GetHashCode());
        Assert.True(grant.Lists("example.com"));
        Assert.False(grant.Lists("example.org"));
        Assert.Equal(Sha256Digest.Compute("x"u8), Sha256Digest.Compute("x"u8));
    }
}
