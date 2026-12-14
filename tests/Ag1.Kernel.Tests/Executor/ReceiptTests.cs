using System.Security.Cryptography;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// Design spec §7.3.3 step 5, §7.5: the tool host's answer is believed only when its receipt accounts for
/// everything it sent. Output is stored as it arrives; an answer that does not add up is no answer, and the
/// operation is interrupted with its effect unknown.
/// </summary>
public sealed class ReceiptTests
{
    private const string Shell = """{"command":"Get-ChildItem"}""";
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    private static readonly JsonElement NoData = JsonDocument.Parse("{}").RootElement.Clone();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Lies =>
        ["missing-stream", "unlisted-stream", "wrong-digest", "wrong-length", "wrong-tool", "wrong-result-digest", "chunk-out-of-order", "chunk-too-big", "unreadable-receipt"];

    private static async Task<KernelBench> AutonomousAsync(params (string Id, string Name, string Arguments)[] calls)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(calls), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        return bench;
    }

    [Fact]
    public async Task What_a_tool_prints_is_stored_as_it_arrives_and_the_receipt_accounts_for_it()
    {
        // Eight megabytes in the largest chunks allowed: eight times what may wait in memory.
        const int Chunks = 128;
        byte[] chunk = [.. Enumerable.Range(0, ToolOutputChunk.MaxBytes).Select(static value => (byte)('a' + (value % 26)))];
        await using KernelBench bench = await AutonomousAsync(("c1", "shell", Shell));
        bench.Tools.On("shell", async call =>
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int seq = 0; seq < Chunks; seq++)
            {
                await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, chunk, seq), call.Cancellation);
                hash.AppendData(chunk);
            }

            var summary = new StreamSummary(ToolStreams.Output, (long)Chunks * chunk.Length, new Sha256Digest(hash.GetHashAndReset()));
            return ScriptedToolHost.Succeeded(call, "{}", EffectCertainty.Committed, streams: [summary]);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ToolReceipt receipt = await ReceiptStore.LoadAsync(bench.Writer.Blobs, events.OfType<OpSucceeded>().Single().ResultDigest, Ct);
        StreamSummary stored = Assert.Single(receipt.Streams);
        byte[] content = await ReceiptStore.ReadAsync(bench.Writer.Blobs, stored.Sha256, Ct);
        Assert.Equal(((long)Chunks * chunk.Length, stored.Sha256), (content.LongLength, Sha256Digest.Compute(content)));
        Assert.Single(events.OfType<SessionWorkspaceMutated>());
    }

    [Theory]
    [MemberData(nameof(Lies))]
    public async Task An_answer_that_does_not_add_up_is_no_answer(string lie)
    {
        await using KernelBench bench = await AutonomousAsync(("c1", "shell", Shell));
        bench.Tools.On("shell", call => LieAsync(call, lie));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpStarted>().Single().OperationId;
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(new OpInterrupted(operation, EffectCertainty.Unknown), events.OfType<OpInterrupted>().Single());
        Assert.Empty(events.OfType<OpSucceeded>());
        Assert.Empty(events.OfType<SessionWorkspaceMutated>());
        Assert.Contains($"({ErrorCodes.ToolInterrupted.Value})", bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_stopped_at_its_time_limit_is_a_failure_that_may_have_changed_the_workspace()
    {
        await using KernelBench bench = await AutonomousAsync(("c1", "shell", Shell));
        var failure = new ToolFailure(ErrorCodes.ToolTimedOut.Value, ErrorCodes.ToolTimedOut.Class, "The command ran into its time limit.");
        bench.Tools.On("shell", _ => ValueTask.FromResult(ScriptedToolHost.Result(ToolStatus.TimedOut, new ToolReceipt("shell", EffectCertainty.Committed, failure, null, [], NoData))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpFailed failed = events.OfType<OpFailed>().Single();
        Assert.Equal((ErrorCodes.ToolTimedOut.Value, EffectCertainty.Committed), (failed.ErrorCode, failed.Effect));
        Assert.Equal(failed.OperationId, events.OfType<SessionWorkspaceMutated>().Single().OperationId);
        Assert.True(bench.Model.Requests[1].ToolResults().Single().IsError);
    }

    [Theory]
    [InlineData(EffectCertainty.Committed, EffectCertainty.Unknown, 1)]
    [InlineData(EffectCertainty.None, EffectCertainty.None, 0)]
    public async Task A_command_the_tool_host_stopped_is_cancelled_and_not_taken_at_its_word_for_what_it_finished(EffectCertainty reported, EffectCertainty journaled, int mutations)
    {
        await using KernelBench bench = await AutonomousAsync(("c1", "shell", Shell));
        var failure = new ToolFailure(ErrorCodes.ToolCancelled.Value, ErrorCodes.ToolCancelled.Class, "The command was cancelled and stopped.");
        bench.Tools.On("shell", _ => ValueTask.FromResult(ScriptedToolHost.Result(ToolStatus.Cancelled, new ToolReceipt("shell", reported, failure, null, [], NoData))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(journaled, events.OfType<OpCancelled>().Single().Effect);
        Assert.Empty(events.OfType<OpInterrupted>());
        Assert.Equal(mutations, events.OfType<SessionWorkspaceMutated>().Count());
        Assert.Contains($"({ErrorCodes.ToolCancelled.Value})", bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_action_whose_tier_the_workspace_does_not_offer_is_denied()
    {
        await using KernelBench bench = await AutonomousAsync(("c1", "write", Write));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [ContainmentTier.ReadOnly] };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("TierUnavailable", events.OfType<OpDenied>().Single().Reason);
        Assert.False(bench.Tools.Files.ContainsKey("out.txt"));
        Assert.Contains(
            RequestText.ErrorLine(ErrorCodes.ActionDenied, "The sandbox this tool needs cannot run on this PC now, so it did not run. Trying again will not help; tell the user, who has to fix the setup."),
            bench.Model.Requests[1].ToolResults().Single().Content,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_whose_dry_run_fails_is_never_asked_about_and_the_model_is_told_why()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("It exists already."));
        bench.Tools.Files["out.txt"] = "already here\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(["write.preview"], events.OfType<OpProposed>().Select(static proposed => proposed.Kind), StringComparer.Ordinal);
        Assert.Equal(ErrorCodes.PathCasMismatch.Value, events.OfType<OpFailed>().Single().ErrorCode);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal("already here\n", bench.Tools.Files["out.txt"]);
        Assert.Contains($"({ErrorCodes.PathCasMismatch.Value})", bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_of_a_later_answer_with_an_earlier_calls_id_and_arguments_is_a_call_of_its_own_with_a_key_of_its_own()
    {
        // Audit 2026-12-02 K9: this test asserted the defect, that the second call was given the first call's result unrun. The key
        // of a call names the request whose answer made it, so a server that reuses ids (call_0) never gets an earlier result.
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Say("Done."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        Assert.Equal(2, bench.Tools.ToolCalls.Count);
        OpProposed[] proposed = [.. FreshnessChecks.Without(await bench.EventsAsync(session.SessionId)).OfType<OpProposed>()];
        Assert.Equal(2, proposed.Select(static one => one.IdempotencyKey).Distinct().Count());
        Assert.Equal(2, bench.Model.Requests[2].ToolResults().Count);
    }

    [Fact]
    public async Task A_ticket_that_lapsed_before_the_start_is_voided_and_nothing_is_sent()
    {
        await using KernelBench bench = await AutonomousAsync(("c1", "shell", Shell));
        bench.WrapWriter = writer => new InterceptingWriter(writer, batch =>
        {
            if (batch.Events.Any(static one => string.Equals(one.Type, EventTypes.TicketIssued, StringComparison.Ordinal)))
            {
                bench.Journal.Clock.Advance(TimeSpan.FromSeconds(61));
            }

            return Task.CompletedTask;
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpProposed>().Single().OperationId;
        Assert.Single(events.OfType<TicketVoided>());
        Assert.Equal(new OpCancelled(operation, EffectCertainty.None), events.OfType<OpCancelled>().Single());
        Assert.Empty(events.OfType<OpStarted>());
        Assert.Empty(bench.Tools.Calls);
    }

    /// <summary>A tool host whose answer is wrong in one way.</summary>
    private static async ValueTask<ToolHostResult> LieAsync(ScriptedCall call, string lie)
    {
        byte[] sent = "three lines\nof output\nfrom the tool\n"u8.ToArray();
        var honest = new StreamSummary(ToolStreams.Output, sent.Length, Sha256Digest.Compute(sent));
        switch (lie)
        {
            case "missing-stream":
                return ScriptedToolHost.Succeeded(call, "{}", streams: [honest]);
            case "chunk-out-of-order":
                await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, sent, Seq: 3), call.Cancellation);
                return ScriptedToolHost.Succeeded(call, "{}", streams: [honest]);
            case "chunk-too-big":
                await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, new byte[ToolOutputChunk.MaxBytes + 1], Seq: 0), call.Cancellation);
                return ScriptedToolHost.Succeeded(call, "{}");
            default:
                break;
        }

        await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, sent, Seq: 0), call.Cancellation);
        ToolHostResult truthful = ScriptedToolHost.Succeeded(call, "{}", streams: [honest]);
        return lie switch
        {
            "unlisted-stream" => ScriptedToolHost.Succeeded(call, "{}"),
            "wrong-digest" => ScriptedToolHost.Succeeded(call, "{}", streams: [honest with { Sha256 = Sha256Digest.Compute("something else"u8) }]),
            "wrong-length" => ScriptedToolHost.Succeeded(call, "{}", streams: [honest with { Bytes = sent.Length + 1 }]),
            "wrong-tool" => ScriptedToolHost.Result(ToolStatus.Succeeded, new ToolReceipt("read", EffectCertainty.None, Error: null, Target: null, [honest], NoData)),
            "wrong-result-digest" => truthful with { ResultDigest = Sha256Digest.Compute("another receipt"u8) },
            "unreadable-receipt" => truthful with { Receipt = "this is not a receipt"u8.ToArray() },
            _ => throw new ArgumentOutOfRangeException(nameof(lie), lie, "not a lie this test knows"),
        };
    }
}
