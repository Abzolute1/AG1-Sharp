using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec §7.12.5 CV-8, through the whole kernel and a real journal: every message is worded once, when
/// it is produced, and recorded in the batch of the event that produced it — the prompt with its turn's start,
/// an answer with its response, a tool result as soon as it exists. After a restart an answer is read back and
/// its response is never put together again, not even an answer no request had shown yet. A tool call keeps
/// the spelling the model gave its arguments, while what binds it is their canonical form. And a session from
/// before conversations were recorded gets a durable replay boundary where its recording begins.
/// </summary>
public sealed class RecordingTests
{
    private const string Spelled = "{ \"path\" :\t\"f\\u0031.txt\",\n  \"limit\": 5 }";
    private const string Plain = """{"limit":5,"path":"f1.txt"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_message_is_recorded_with_the_event_that_produced_it_before_any_request_shows_it()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"f1.txt"}"""), ("c2", "read", """{"path":"f2.txt"}""")),
            ModelScript.Say("Done."));
        bench.Tools.Files["f1.txt"] = "one\n";
        bench.Tools.Files["f2.txt"] = "two\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read both", Ct);

        IReadOnlyList<EventPayload> events = FreshnessChecks.Without(await bench.EventsAsync(session.SessionId));
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;

        // The prompt stands right after its turn's start, and each answer right after its response.
        long[] RecordedAfter(int at) => [.. Assert.IsType<ContextRecorded>(events[at + 1]).Messages.Select(static message => message.MessageSeq)];
        int[] responses = [.. Enumerable.Range(0, events.Count).Where(at => events[at] is TurnModelResponded)];
        Assert.Equal([1L], RecordedAfter(Index(events, static payload => payload is TurnStarted)));
        // An answer is recorded after the tail its request sent (audit 2026-12-02, V1).
        Assert.Equal([[2L, 3L], [6L, 7L]], responses.Select(RecordedAfter));

        // Each tool result is recorded as soon as its operation has settled, before the next request is compiled.
        int[] settled = [.. Enumerable.Range(0, events.Count).Where(at => events[at] is OpSucceeded)];
        int next = Index(events, static payload => payload is ContextCompiled { Request: 2 });
        Assert.Equal([[4L], [5L]], settled.Select(RecordedAfter));
        Assert.All(settled, at => Assert.True(at < next));

        // So a request is compiled from recorded messages only: what it shows is what the journal already names.
        int request = 0;
        long recorded = 0;
        foreach (EventPayload payload in events)
        {
            recorded += payload is ContextRecorded joined ? joined.Messages.Count : 0;
            if (payload is ContextCompiled)
            {
                Assert.Equal(requests[request++].Messages.Count - 1, recorded);
            }
        }

        // And the stored bytes are the messages the model was sent; the last one no request has shown yet.
        RecordedMessage[] all = [.. events.OfType<ContextRecorded>().SelectMany(static joined => joined.Messages)];
        Assert.Equal([1L, 2L, 3L, 4L, 5L, 6L, 7L], all.Select(static message => message.MessageSeq));
        for (int at = 0; at < 4; at++)
        {
            Assert.True(RequestPrefix.SameBytes(requests[1].Messages[at], (await RecordedHistory.ReadMessageAsync(bench.Writer.Blobs, all[at].Digest, Ct)).Message));
        }

        Assert.Equal(["Done."], Texts((await RecordedHistory.ReadMessageAsync(bench.Writer.Blobs, all[6].Digest, Ct)).Message));
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task An_answer_is_read_back_after_a_restart_and_its_response_is_never_put_together_again()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", """{"path":"f1.txt"}""")), ModelScript.Say("One."));
        bench.Tools.Files["f1.txt"] = "one\n";
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await session.PromptAsync("first", Ct);
        int before = (await bench.EventsAsync(id)).Count;

        // A later build, which would put the same responses together differently.
        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        var later = (MutatedRenderer)bench.Options.Renderer;
        bench.Answer(ModelScript.Say("Two."), ModelScript.Say("Three."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        Assert.Equal(0, later.Answers);
        await reopened.PromptAsync("second", Ct);
        await reopened.PromptAsync("third", Ct);

        // "One." closed the first turn: no request of the earlier build had shown it. It is the stored answer all the same.
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        Assert.Equal(["One."], Texts(requests[0].Messages[5]));
        Assert.Equal(["One."], Texts(requests[1].Messages[5]));

        // The later build is at work: the answers it received carry its sign, and those are the only ones it put together.
        Assert.Equal(["Two." + MutatedRenderer.AnswerSign], Texts(requests[1].Messages[8]));
        Assert.Equal(2, later.Answers);
        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        Assert.Empty(after.OfType<ContextMigrated>());
        Assert.Equal([7L, 8L, 9L, 10L, 11L, 12L], after.OfType<ContextRecorded>().SelectMany(static joined => joined.Messages).Select(static message => message.MessageSeq));
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task A_tool_call_keeps_the_spelling_the_model_gave_its_arguments_and_is_bound_by_their_canonical_form()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "read", Spelled)), ModelScript.Call(("c2", "read", Plain)), ModelScript.Say("Done."));
        bench.Tools.Files["f1.txt"] = "one\ntwo\n";
        var executed = new List<(string Canonical, Sha256Digest Digest)>();
        bench.Tools.BeforeExecute = call =>
        {
            if (!string.Equals(call.Tool, "digest", StringComparison.Ordinal))
            {
                executed.Add((Encoding.UTF8.GetString(call.ArgsCanonical.Span), call.ArgsDigest));
            }

            return Task.CompletedTask;
        };
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;

        await session.PromptAsync("read it twice", Ct);

        // Both spellings are one action: the tool ran the same canonical bytes under the same digest.
        Assert.Equal(2, executed.Count);
        Assert.Equal(executed[0], executed[1]);
        Assert.Equal(Plain, executed[0].Canonical);
        Assert.True(bench.Catalog.TryPrepare("read", new ToolCallBlock("c1", "read", Spelled).Arguments, out PreparedToolCall? prepared, out _));
        Assert.Equal(Plain, Encoding.UTF8.GetString(prepared.ArgsCanonical.Span));

        // The model is shown its own calls byte for byte as it wrote them.
        IReadOnlyList<ModelRequest> sent = bench.Model.Requests;
        Assert.Equal([Spelled, Plain], Calls(sent[^1]).Select(static call => call.ArgumentsText), StringComparer.Ordinal);

        // And so does every later build: in a replay of what was sent, and in what it sends next.
        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
        Assert.All(Enumerable.Range(0, sent.Count), at => Assert.Empty(RequestBytes.Differences(sent[at], replayed[at].Request!)));
        bench.Answer(ModelScript.Say("Again."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("second", Ct);
        Assert.Equal([Spelled, Plain], Calls(bench.Model.Requests[0]).Select(static call => call.ArgumentsText), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_session_from_before_conversations_were_recorded_gets_a_replay_boundary_where_its_recording_begins()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        Sha256Digest earlier = await OldTurnAsync(bench, id, "first", "The old answer.");

        await bench.CrashAndRestartAsync();
        bench.Answer(ModelScript.Say("The new answer."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("second", Ct);

        // The boundary stands once, in the batch that starts the first turn after the migration, and names the
        // one request made before it; the whole conversation is recorded with it.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        int started = Index(events, static payload => payload is TurnStarted, skip: 1);
        ContextMigrated boundary = Assert.IsType<ContextMigrated>(events[started + 1]);
        Assert.Equal((((TurnStarted)events[started]).TurnId, 1), (boundary.TurnId, boundary.Requests));
        Assert.Equal([1L, 2L, 3L], Assert.IsType<ContextRecorded>(events[started + 2]).Messages.Select(static message => message.MessageSeq));
        Assert.Single(events.OfType<ContextMigrated>());
        ModelRequest sent = Assert.Single(bench.Model.Requests);
        Assert.Equal(["The old answer."], Texts(sent.Messages[1]));

        // A replay says so: the request before the boundary cannot be put together, every request after it can.
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
        Assert.Equal(2, replayed.Count);
        Assert.Equal((earlier, null), (replayed[0].Digest, replayed[0].Request));
        Assert.Empty(RequestBytes.Differences(sent, replayed[1].Request!));

        // From the boundary on the session is like any other: a later build reads the old answer back as recorded.
        await bench.CrashAndRestartAsync();
        bench.BecomeALaterBuild();
        bench.Answer(ModelScript.Say("And on."));
        SessionActor again = await bench.OpenSessionAsync(id);
        await again.ResumeAsync(Ct);
        await again.PromptAsync("third", Ct);
        Assert.Equal(["The old answer."], Texts(bench.Model.Requests[0].Messages[1]));
        // Where recorded tails begin: the old answer has none before it, the new one the tail it was written after.
        Assert.IsType<TailMessage>(bench.Model.Requests[0].Messages[3]);
        Assert.Equal(["The new answer."], Texts(bench.Model.Requests[0].Messages[4]));
        Assert.Single((await bench.EventsAsync(id)).OfType<ContextMigrated>());
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    /// <summary>
    /// Writes one turn the way journal schema 3 held it: the prompt and the raw response as blobs, a compiled
    /// request without parts, and nothing of the conversation recorded. Returns the request's digest.
    /// </summary>
    private static async Task<Sha256Digest> OldTurnAsync(KernelBench bench, SessionId id, string prompt, string answer)
    {
        SessionRow row = (await bench.Reader.FindSessionAsync(id, Ct))!;
        BlobReference asked = await ReceiptStore.StoreAsync(bench.Writer.Blobs, Encoding.UTF8.GetBytes(prompt));
        BlobReference answered = await ReceiptStore.StoreAsync(bench.Writer.Blobs, ModelCodec.EncodeEvents(ModelScript.Say(answer)));
        Sha256Digest request = Sha256Digest.Compute("a request of an earlier build"u8);
        TurnId turn = TurnId.New(bench.Journal.Ids);
        await bench.AppendToSessionAsync(id, new TurnStarted(turn, asked.Digest, asked.Size, Sha256Digest.Compute("tools"u8), row.PolicyRevision));
        await bench.AppendToSessionAsync(id, new ContextCompiled(turn, 1, request, new ContextStats(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240)), new TurnModelRequested(turn, 1, request));
        await bench.AppendToSessionAsync(id, new TurnModelResponded(turn, 1, answered.Digest, answered.Size, InputTokens: 100, OutputTokens: 10, StopReason.EndTurn));
        await bench.AppendToSessionAsync(id, new TurnEnded(turn, TurnOutcome.EndTurn));
        return request;
    }

    private static int Index(IReadOnlyList<EventPayload> events, Func<EventPayload, bool> wanted, int skip = 0) =>
        Enumerable.Range(0, events.Count).Where(at => wanted(events[at])).Skip(skip).First();

    private static string[] Texts(ModelMessage message) => [.. Assert.IsType<AssistantMessage>(message).Blocks.OfType<TextBlock>().Select(static block => block.Text)];

    private static IEnumerable<ToolCallBlock> Calls(ModelRequest request) =>
        request.Messages.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>());
}
