using System.Text.Json;
using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary><c>ag1s session timeline</c> (2026-12-10): a run's entries and totals from its journal events alone.</summary>
public sealed class TimelineTests
{
    private static readonly SessionId Session = new(5);
    private static readonly TurnId Turn = new(7);
    private static readonly Sha256Digest D1 = Sha256Digest.Compute("1"u8);
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 21, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Only_the_conversation_answer_supplies_the_timeline_token_breakdown()
    {
        var answer = new ModelUsageRecorded(Turn, 1, "provider", "model", "2026-12-10", 40, 50, 10, 0, 20, 9);
        ModelUsageRecorded extra = answer with { CacheRead = 0, CacheWrite = 0, Reasoning = 0 };
        TimelineBody timeline = Timeline.Of(Session, Events(
            (0, new TurnStarted(Turn, D1, 12, D1, new PolicyRevision(D1))),
            (100, extra with { Source = ModelUsageSource.Summary }),
            (200, new TurnModelRequested(Turn, 1, D1)),
            (300, extra with { Source = ModelUsageSource.Interrupted }),
            (400, new TurnModelResponded(Turn, 1, D1, 512, 100, 20, StopReason.EndTurn)),
            (400, answer),
            (500, extra with { Source = ModelUsageSource.Decision }),
            (600, extra))); // Legacy decision records have no source.
        TimelineEntryBody request = Assert.Single(timeline.Entries, static entry => string.Equals(entry.Kind, TimelineKinds.Request, StringComparison.Ordinal));
        Assert.Equal((50L, 10L, 9L), (request.CachedTokens, request.CacheWriteTokens, request.ReasoningTokens));
    }

    [Fact]
    public void Each_turn_request_retry_rebase_guard_block_and_goal_change_is_one_entry_with_its_time_and_the_totals_add_them_up()
    {
        List<JournalEventBody> events = Events(
            (0, new SessionCreated(new WorkspaceId(1), new PolicyRevision(D1))),
            (1_000, new TurnStarted(Turn, D1, 12, D1, new PolicyRevision(D1), GoalTurn: 2)),
            (1_100, new TurnModelRequested(Turn, 1, D1)),
            (2_000, new TurnRetryScheduled(Turn, 1, 2, 750, ErrorClass.Transient, "AG1-PRV-017")),
            (5_300, new ModelUsageRecorded(Turn, 1, "anthropic", "m", "2026-12-10", 100, 2_000, 50, 0, 300, 120, "USD", new Ag1.Domain.Providers.Pricing.TokenRates(1, 1, 1, 1, 1), 1, AtMost: false)),
            (5_300, new TurnModelResponded(Turn, 1, D1, 512, 2_150, 300, StopReason.ToolUse, CachedInputTokens: 2_000)),
            (5_400, new ContextRebased(Turn, 2, RebaseReason.Pressure, 4, 90_000, 41_000, Rewrite: new RewriteReport(RewriteTrigger.Headroom, 12_000, 49_000, ReachedLowWater: true))),
            (5_500, new GuardBlocked("ls", D1)),
            (6_000, new TurnEnded(Turn, TurnOutcome.EndTurn)),
            (6_100, new GoalStalled(new GoalId(3), StallReason.NoProgress)));

        TimelineBody timeline = Timeline.Of(Session, events);
        string text = Timeline.Text(timeline);

        Assert.Equal<string>(
            [TimelineKinds.SessionCreated, TimelineKinds.TurnStarted, TimelineKinds.Retry, TimelineKinds.Request, TimelineKinds.Rebased, TimelineKinds.GuardBlocked, TimelineKinds.TurnEnded, TimelineKinds.GoalStalled],
            timeline.Entries.Select(static entry => entry.Kind),
            StringComparer.Ordinal);
        TimelineEntryBody request = timeline.Entries[3];
        Assert.Equal((1, 1, 1, 4_200L, 2_150L, 2_000L, 50L, 300L, 120L, "toolUse"), (request.Turn, request.Request, request.Number, request.DurationMs, request.InputTokens, request.CachedTokens, request.CacheWriteTokens, request.OutputTokens, request.ReasoningTokens, request.Stop));
        TimelineEntryBody retry = timeline.Entries[2];
        Assert.Equal((2, 750, "transient", "AG1-PRV-017"), (retry.Attempt, retry.DelayMs, retry.ErrorClass, retry.Code));
        Assert.Equal(("pressure", 12_000L), (timeline.Entries[4].Reason, timeline.Entries[4].CacheLostTokens));
        Assert.Equal(("endTurn", 5_000L, 1), (timeline.Entries[6].Outcome, timeline.Entries[6].DurationMs, timeline.Entries[6].Requests));
        Assert.Equal("noProgress", timeline.Entries[7].Reason);
        Assert.Equal(2, timeline.Entries[1].GoalTurn);
        TimelineTotalsBody totals = timeline.Totals;
        Assert.Equal((1, 1, 2_150L, 2_000L, 300L, 4_200L, 1, 1, 12_000L, 1, 1), (totals.Turns, totals.Requests, totals.InputTokens, totals.CachedTokens, totals.OutputTokens, totals.RequestMs, totals.Retries, totals.Rebases, totals.CacheLostTokens, totals.GuardBlocks, totals.GoalStalls));
        Assert.Equal(1, totals.RetryCodes["AG1-PRV-017"]);

        Assert.StartsWith("session ses_00000000000000000000000000000005: 1 turn, 1 request, 2026-12-10 21:00:00Z to 2026-12-10 21:00:06Z (0:00:06)\ntime (UTC)  since    what\n", text, StringComparison.Ordinal);
        Assert.Contains("21:00:01    0:00:01  turn        turn 1 " + Turn + " started by the harness to carry the goal on (goal turn 2)\n", text, StringComparison.Ordinal);
        Assert.Contains("21:00:02    0:00:02  retry       request 1/1 failed (transient AG1-PRV-017); attempt 2 after 750 ms\n", text, StringComparison.Ordinal);
        Assert.Contains("request     #1 1/1  4.2 s  in 2,150 (cached 2,000, written 50)  out 300 (reasoning 120)  stop toolUse\n", text, StringComparison.Ordinal);
        Assert.Contains("rebase      request 1/2 rewrites what was sent (pressure): history 90,000 > 41,000 tokens, 4 messages unchanged; about 12,000 tokens the cache lost (headroom)\n", text, StringComparison.Ordinal);
        Assert.Contains("guard       the repetition guard blocked a ls call it had seen twice with the same result\n", text, StringComparison.Ordinal);
        Assert.Contains("turn        turn 1 ended endTurn after 5.0 s and 1 request: the model finished its answer\n", text, StringComparison.Ordinal);
        Assert.Contains("goal        goal stalled: no progress in three turns in a row\n", text, StringComparison.Ordinal);
        Assert.EndsWith(
            "totals\n  turns         1 (endTurn 1)\n  requests      1, 2,150 tokens in (cached 2,000, written to the cache 50), 300 out (reasoning 120), 4.2 s waiting for answers\n"
            + "  retries       1 (AG1-PRV-017 1)\n  rebases       1 (pressure 1), about 12,000 tokens the cache lost\n  compactions   0 activated, 0 abandoned\n"
            + "  guard blocks  1 (ls 1)\n  goal stalls   1 (noProgress 1)\n",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_through_the_host_has_its_turns_and_requests_for_the_owner_and_for_another_role_alike()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionId session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "ls", """{"path":"."}""")), ModelScript.Say("Listed.")))).SessionId;
        await owner.PromptAsync(session, "list it");

        var terminal = ScriptedTerminal.ApprovingHostControl();
        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "session", "timeline", session.ToString());
        var missing = ScriptedTerminal.ApprovingHostControl();
        int none = await RunTests.AgAsync(bench, missing, offline: true, "session", "timeline", new SessionId(999).ToString());
        IReadOnlyList<JournalEventBody> owned = await ReadAsAsync(bench, session, ScriptedTerminal.ApprovingHostControl());
        IReadOnlyList<JournalEventBody> scanned = await ReadAsAsync(bench, session, new ScriptedTerminal());

        Assert.Equal((ExitCodes.Success, ExitCodes.Failure), (exit, none));
        Assert.Matches(@"^session ses_\w+: 1 turn, 2 requests, ", terminal.Output);
        Assert.Matches(@"turn        turn 1 trn_\w+ started by a prompt\n", terminal.Output);
        Assert.Matches(@"request     #1 1/1  [^ ]+ [^ ]+  in [\d,]+ \(cached [\d,]+\)  out [\d,]+  stop toolUse\n", terminal.Output);
        Assert.Matches(@"request     #2 1/2  .*stop endTurn\n", terminal.Output);
        Assert.Matches(@"turn        turn 1 ended endTurn after .* and 2 requests: the model finished its answer\n", terminal.Output);
        Assert.Contains("the journal has no session", Assert.Single(missing.Errors), StringComparison.Ordinal);
        Assert.Equal(owned.Select(static one => one.Seq), scanned.Select(static one => one.Seq));
    }

    /// <summary>The session's events as a connection of the terminal's role reads them: the owner's for an interactive one, automation's otherwise.</summary>
    private static async Task<IReadOnlyList<JournalEventBody>> ReadAsAsync(HostBench bench, SessionId session, ScriptedTerminal terminal)
    {
        await using Cli.Hosting.HostLink link = (await Cli.Hosting.HostLink.OpenAsync(new CliContext(terminal, new BenchConnector(bench.Options.PipeName), Offline: true, "9.9.9", TimeProvider.System), start: false, Ct))!;
        Assert.Equal(terminal.IsInteractive, link.IsOwner);
        return await SessionEvents.ReadAsync(link, session, Ct);
    }

    private static List<JournalEventBody> Events(params (int AtMs, EventPayload Payload)[] events)
    {
        var bodies = new List<JournalEventBody>();
        foreach ((int at, EventPayload payload) in events)
        {
            EventDescriptor descriptor = EventRegistry.DescriptorOf(payload);
            using JsonDocument json = JsonDocument.Parse(EventRegistry.Encode(payload));
            bodies.Add(new JournalEventBody(bodies.Count + 1, StreamId.ForSession(Session).ToString(), bodies.Count + 1, descriptor.Type, descriptor.SchemaVersion, Start.AddMilliseconds(at), json.RootElement.Clone()));
        }

        return bodies;
    }
}
