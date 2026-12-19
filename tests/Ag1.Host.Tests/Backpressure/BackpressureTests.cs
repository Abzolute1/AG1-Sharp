using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Backpressure;

/// <summary>
/// Design spec AC-3.12, §7.1 CO-5: output is bounded by stopping the tool, never by the Host's memory; and a
/// subscriber that stops reading holds nothing up, loses no journal event, and is told when text was dropped.
/// </summary>
[Collection(MemoryMeasurement.Name)]
public sealed class BackpressureTests
{
    private const long Mebibyte = 1024 * 1024;

    private static void InterlockedMax(ref long target, long value)
    {
        long seen = Interlocked.Read(ref target);
        while (value > seen)
        {
            long before = Interlocked.CompareExchange(ref target, value, seen);
            if (before == seen)
            {
                return;
            }

            seen = before;
        }
    }


    [Fact]
    public async Task A_command_that_prints_a_gigabyte_is_stopped_at_the_limit_and_the_Host_stays_small()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        await owner.SetModeAsync("autonomous");
        const string Flood = """{"command":"$s = 'x' * 1048576; for ($i = 0; $i -lt 1100; $i++) { [Console]::Out.Write($s) }","timeoutMs":600000}""";
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "shell", Flood)), ModelScript.Say("Done.")));
        long baseline = GC.GetTotalMemory(forceFullCollection: true);
        long peak = baseline;

        // The Host's live memory is sampled by a timer while the turn runs; the test itself waits only for the turn.
        TurnResultBody result;
        await using (TimeProvider.System.CreateTimer(_ => InterlockedMax(ref peak, GC.GetTotalMemory(forceFullCollection: true)), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(50)))
        {
            result = await owner.PromptAsync(session.SessionId, "Print a lot.");
        }

        peak = Math.Max(Interlocked.Read(ref peak), GC.GetTotalMemory(forceFullCollection: true));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        OpFailed failed = events.OfType<OpFailed>().Single();
        ToolReceipt receipt = await bench.ReceiptAsync(failed.ResultDigest);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(ErrorCodes.ToolOutputLimit.Value, failed.ErrorCode);
        Assert.True(receipt.Data.GetProperty("outputLimit").GetBoolean());
        // The producer stops before forwarding a chunk that would cross the cap. At most one chunk can be missing.
        const long limit = Tools.ToolLimits.ShellOutputLimitBytes;
        Assert.Equal(8 * Mebibyte, limit);
        Assert.InRange(receipt.FindStream(ToolStreams.Output)!.Bytes, limit - ToolOutputChunk.MaxBytes + 1, limit);
        Assert.True(peak - baseline < 64 * Mebibyte, $"the Host's memory grew by {(peak - baseline) / Mebibyte} MiB while the command printed");
    }

    [Fact]
    public async Task A_subscriber_that_stops_reading_holds_nothing_up_loses_no_journal_event_and_is_told_to_resync()
    {
        const int Deltas = 3 * Subscription.TextCapacity;
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        IReadOnlyList<ModelEvent> long_answer = [.. Enumerable.Range(0, Deltas).Select(static at => (ModelEvent)new TextDelta($"word{at} ")), new Stop(StopReason.EndTurn)];
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(long_answer));
        TestClient stalled = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        stalled.Stall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await stalled.SubscribeAsync(fromSeq: 1);

        // The turn runs to its end although one subscriber reads nothing.
        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Say a lot.");
        long head = (await owner.StatusAsync()).Head;
        stalled.Stall.SetResult();
        await stalled.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, one => one.Seq == head);

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(Enumerable.Range(1, (int)head).Select(static seq => (long)seq), stalled.EventsOf<JournalEventBody>(UiMethods.JournalEvent).Select(static one => one.Seq));
        Assert.NotEmpty(stalled.EventsOf<ResyncBody>(UiMethods.Resync));
        Assert.InRange(stalled.EventsOf<TurnTextBody>(UiMethods.TurnText).Count, 1, Deltas - 1);
    }

    [Fact]
    public async Task A_subscriber_that_keeps_up_receives_every_text_event_in_order()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        IReadOnlyList<ModelEvent> answer = [new TextDelta("Hel"), new TextDelta("lo, "), new TextDelta("world."), new Stop(StopReason.EndTurn)];
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(answer));
        SubscribedBody subscribed = await owner.SubscribeAsync();

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Greet.");
        await owner.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static one => string.Equals(one.Type, EventTypes.TurnEnded, StringComparison.Ordinal));

        Assert.Equal("Hello, world.", result.FinalText);
        Assert.Equal(["Hel", "lo, ", "world."], owner.EventsOf<TurnTextBody>(UiMethods.TurnText).Select(static text => text.Text), StringComparer.Ordinal);
        Assert.All(owner.EventsOf<JournalEventBody>(UiMethods.JournalEvent), one => Assert.True(one.Seq > subscribed.Head));
        Assert.Empty(owner.EventsOf<ResyncBody>(UiMethods.Resync));
    }
}
