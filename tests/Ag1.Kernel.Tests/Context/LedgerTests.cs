using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec §7.12, AC-4.24 to AC-4.26, through the whole kernel and a real journal: what the compiler
/// reduces is journaled in the batch of the request that shows it, before that request leaves; a request keeps
/// the bytes of the one before unless a journaled rebase lies between them (CV-1); what a stub stands for is
/// read back through its artifact (CV-2); and a session reopened after a crash sends the same projection,
/// because the ledger is in the journal and not in memory (CV-5, CV-6).
/// </summary>
public sealed class LedgerTests
{
    private const int SmallWindow = 17_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Below_pressure_nothing_is_reduced_and_only_a_result_that_could_be_gets_an_artifact()
    {
        await using KernelBench bench = await ReadingAsync(rounds: 3, window: 200_000);
        bench.Tools.Files["f1.txt"] = "short\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read them", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<ContextReduced>());
        Assert.Empty(events.OfType<ContextRebased>());
        Assert.All(events.OfType<ContextCompiled>(), static compiled => Assert.False(compiled.Compile!.Rebase));
        Assert.Empty(RequestPrefix.Problems(bench.Model.Requests));

        // Three results; the short one could never be replaced by a stub, so nothing is recorded for it.
        ArtifactRecorded[] artifacts = [.. events.OfType<ArtifactRecorded>()];
        Assert.Equal(2, artifacts.Length);
        Assert.All(artifacts, static artifact => Assert.Equal((ArtifactKind.Result, "read"), (artifact.Kind, artifact.Tool)));
        Assert.All(artifacts, static artifact => Assert.True(artifact.Bytes >= ContextCompiler.ResultStubBytes));
        // Each answer stands after the tail it was written after (audit 2026-12-02, V1).
        Assert.Equal([7L, 10L], artifacts.Select(static artifact => artifact.MessageSeq!.Value));
        Assert.Equal(FreshnessChecks.Without(events).OfType<OpSucceeded>().Skip(1).Select(static succeeded => succeeded.OperationId), artifacts.Select(static artifact => artifact.OperationId!.Value));

        // Every message of the conversation is recorded when it is produced, in order, each once: the closing
        // answer too, which no request has shown yet.
        Assert.Equal(Enumerable.Range(1, 12).Select(static seq => (long)seq), events.OfType<ContextRecorded>().SelectMany(static recorded => recorded.Messages).Select(static message => message.MessageSeq));
    }

    [Fact]
    public async Task Under_pressure_every_reduction_is_journaled_with_its_request_before_the_request_leaves()
    {
        await using KernelBench bench = await ReadingAsync(rounds: 24, SmallWindow);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("read them all", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.NotEmpty(events.OfType<ContextRebased>());
        var known = new HashSet<ArtifactId>();
        var rung = new Dictionary<long, Rung>();
        int request = 0;
        for (int at = 0; at < events.Count; at++)
        {
            switch (events[at])
            {
                case ArtifactRecorded artifact:
                    known.Add(artifact.ArtifactId);
                    break;
                case ContextReduced reduced:
                    // Each entry moves a message up, points only at an artifact that exists, and is followed by its request.
                    Assert.All(reduced.Entries, entry => Assert.True(entry.Rung > rung.GetValueOrDefault(entry.MessageSeq)));
                    Assert.All(reduced.Entries, entry => Assert.True(entry.ArtifactId is not { } artifact || known.Contains(artifact)));
                    Assert.All(reduced.Entries, static entry => Assert.True(entry.Rung >= Rung.RoundPruned || entry.StubDigest is not null));
                    foreach (ReducedMessage entry in reduced.Entries)
                    {
                        rung[entry.MessageSeq] = entry.Rung;
                    }

                    Assert.Equal(reduced.Request, events.Skip(at).OfType<ContextCompiled>().First().Request);
                    break;
                case TurnModelRequested requested:
                    ContextCompiled compiled = Assert.IsType<ContextCompiled>(events[at - 1]);
                    Assert.Equal(ModelCodec.RequestDigest(bench.Model.Requests[request]), requested.RequestDigest);
                    CompileReport report = compiled.Compile!;

                    // Within a turn the view only grows (context pass 2B) and may stand above its target until the guard rewrites it:
                    // what is over is reported exactly, and no request goes past the working memory's hard limit. Both measure what the
                    // target measures: the request less the harness states kept in place, which stand outside it (2026-12-11; the
                    // property checks I9 and I13 hold that part to what the wire keeps).
                    Assert.Equal(compiled.Stats.EstimatedTokens, report.FixedTokens + report.TokensAfter + (report.Correction ?? 0));
                    long inView = compiled.Stats.EstimatedTokens - Ag1.Kernel.Context.Working.RewriteScheduler.OffTarget(compiled);
                    Assert.Equal(Math.Max(0, inView - report.Target), report.OverTargetTokens);
                    Assert.True(inView <= report.Target + (report.Target - report.LowWater), $"request {request + 1} holds {inView} tokens");
                    Assert.Equal(report.Rebase, BatchOf(events, at).OfType<ContextRebased>().Any());
                    Assert.Equal(rung.Count, Sum(report.AtRung));
                    request++;
                    break;
                default:
                    break;
            }
        }

        Assert.Equal(bench.Model.Requests.Count, request);
        Assert.Equal(rung.Count, (await bench.Reader.ListLedgerAsync(session.SessionId, Ct)).Select(static row => row.MessageSeq).Distinct().Count());

        // One long turn in a small window: the rewrites within it are the guard's, each journaled with what it was for.
        Assert.All(events.OfType<ContextRebased>(), static rebased => Assert.Equal(RewriteTrigger.Headroom, rebased.Rewrite?.Trigger));
    }

    [Fact]
    public async Task Under_pressure_a_request_keeps_the_bytes_of_the_one_before_up_to_the_first_change_a_rebase_names()
    {
        // A window with room for several rounds between the low-water mark and the target.
        await using KernelBench bench = await ReadingAsync(rounds: 40, window: 32_000);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read them all", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        Assert.Equal(41, requests.Count);
        int[] sent = [.. Enumerable.Range(0, events.Count).Where(at => events[at] is TurnModelRequested)];
        int rebases = 0;
        for (int next = 1; next < requests.Count; next++)
        {
            ContextRebased? rebased = BatchOf(events, sent[next]).OfType<ContextRebased>().SingleOrDefault();
            if (rebased is null)
            {
                Assert.Empty(RequestPrefix.Problems([requests[next - 1], requests[next]]));
                continue;
            }

            rebases++;
            Assert.Equal(RebaseReason.Pressure, rebased.Reason);
            Assert.True(rebased.TokensAfter < rebased.TokensBefore);
            Assert.True(rebased.FirstChangedIndex < requests[next - 1].Messages.Count - 1);
            Assert.All(
                Enumerable.Range(0, rebased.FirstChangedIndex),
                at => Assert.True(RequestPrefix.SameBytes(requests[next - 1].Messages[at], requests[next].Messages[at]), $"request {next + 1}: message {at + 1} changed before the first change the rebase names"));
        }

        // A rebase goes down to the low-water mark, so the requests after it have room and keep their prefix.
        Assert.InRange(rebases, 2, requests.Count / 3);
    }

    [Fact]
    public async Task What_a_stub_stands_for_is_read_back_byte_for_byte_through_its_artifact()
    {
        await using KernelBench bench = await ReadingAsync(rounds: 24, SmallWindow);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("read them all", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        // The results' artifacts; the archives of what left the view are the others (audit 2026-12-02, X4), each named by its marker.
        ArtifactRecorded[] artifacts = [.. events.OfType<ArtifactRecorded>().Where(static artifact => artifact.Kind == ArtifactKind.Result)];
        Assert.Equal(24, artifacts.Length);
        Assert.All(events.OfType<ArtifactRecorded>().Except(artifacts), artifact => Assert.Equal(("context", ArtifactKind.Payload), (artifact.Tool, artifact.Kind)));
        ToolResultMessage[] shown = [.. bench.Model.Requests.SelectMany(static request => request.ToolResults()).Where(static result => result.Content.StartsWith("<untrusted source=\"tool:read\"", StringComparison.Ordinal))];
        foreach (ArtifactRecorded artifact in artifacts)
        {
            // The artifact is the stored text, and that text is what stood inside the envelope the model was shown:
            // the envelope names the digest and the size of its content.
            byte[] text = await ReceiptStore.ReadAsync(bench.Writer.Blobs, artifact.Sha256, Ct);
            string hex = Convert.ToHexStringLower(artifact.Sha256.ToArray());
            ToolResultMessage written = shown.First(result => result.Content.Contains($"op=\"{artifact.OperationId}\"", StringComparison.Ordinal));
            Assert.Equal(artifact.Bytes, text.Length);
            Assert.Contains($" content-sha256=\"{hex}\" bytes=\"{text.Length}\" ", written.Content, StringComparison.Ordinal);
            Assert.Contains(Encoding.UTF8.GetString(text), written.Content, StringComparison.Ordinal);
        }

        // Every message that is no longer sent as written still names where it is kept: a result its artifact,
        // and a message that left the projection is named by the marker that stands in its place.
        ModelRequest last = bench.Model.Requests[^1];
        string history = string.Concat(last.Messages.Take(last.Messages.Count - 1).Select(Text));
        foreach (ReducedMessage entry in events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries).Where(static entry => entry.ArtifactId is not null))
        {
            Assert.Contains(artifacts, artifact => artifact.ArtifactId == entry.ArtifactId);
        }

        // By the last request the older stubs have themselves made room; some request on the way showed one.
        Assert.Contains(bench.Model.Requests, static request => request.ToolResults().Any(static result => result.Content.Contains(StubText.Header, StringComparison.Ordinal)));
        Assert.Contains("lossless externalization", history, StringComparison.Ordinal);
        Assert.Empty(Unpaired(last));
    }

    [Fact]
    public async Task A_session_reopened_after_a_crash_sends_the_same_projection_and_records_nothing_again()
    {
        await using KernelBench bench = await ReadingAsync(rounds: 24, SmallWindow, ModelScript.Say("Read."));
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await session.PromptAsync("read them all", Ct);

        // The long turn left the view above its ceiling; the next prompt rewrites it, as the scheduler does at a prompt boundary
        // (context pass 2B). After that the view is under its ceiling and stays so through the crash.
        await session.PromptAsync("settle", Ct);
        ModelRequest last = bench.Model.Requests[^1];
        IReadOnlyList<LedgerRow> ledger = await bench.Reader.ListLedgerAsync(id, Ct);
        int before = (await bench.EventsAsync(id)).Count;

        await bench.CrashAndRestartAsync();
        bench.Answer(ModelScript.Say("Again."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("second", Ct);

        ModelRequest next = bench.Model.Requests[0];
        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        Assert.False(after.OfType<ContextCompiled>().Single().Compile!.Rebase);
        Assert.Empty(RequestPrefix.Problems([last, next]));
        Assert.Equal(last.Messages.Count + 3, next.Messages.Count);
        Assert.Empty(after.OfType<ArtifactRecorded>());
        Assert.Empty(after.OfType<ContextReduced>());
        Assert.Empty(after.OfType<ContextRebased>());
        Assert.Equal(ledger, await bench.Reader.ListLedgerAsync(id, Ct));
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task A_session_reopened_under_another_configuration_key_makes_one_canonical_rebase()
    {
        await using KernelBench bench = await ReadingAsync(rounds: 6, window: 200_000);
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await session.PromptAsync("read them", Ct);
        Sha256Digest? first = (await bench.Reader.FindSessionAsync(id, Ct))!.ContextKey;
        int before = (await bench.EventsAsync(id)).Count;

        await bench.CrashAndRestartAsync();
        bench.Options = bench.Options with { ModelProfile = "another" };
        bench.Answer(ModelScript.Say("Two."), ModelScript.Say("Three."));
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("second", Ct);
        await reopened.PromptAsync("third", Ct);

        EventPayload[] after = [.. (await bench.EventsAsync(id)).Skip(before)];
        ContextRebased rebased = Assert.Single(after.OfType<ContextRebased>());
        SessionRow row = (await bench.Reader.FindSessionAsync(id, Ct))!;
        Assert.Equal((RebaseReason.Resumed, 0), (rebased.Reason, rebased.FirstChangedIndex));
        Assert.NotEqual(first, rebased.Key);
        Assert.Equal(rebased.Key, row.ContextKey);
        Assert.True(row.LedgerSeq.Value > 0);

        // Canonical: without any pressure, every result outside the protected window is a stub; the window keeps
        // the last three answers before the new prompt and what they called for.
        ReducedMessage[] entries = [.. after.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries)];
        Assert.Equal([4L, 7L, 10L, 13L], entries.Select(static entry => entry.MessageSeq));
        Assert.All(entries, static entry => Assert.Equal(Rung.ResultStub, entry.Rung));
        ModelRequest second = bench.Model.Requests[0];
        Assert.Equal([true, true, true, true, false, false], second.ToolResults().Select(static result => result.Content.Contains(StubText.Header, StringComparison.Ordinal)));
        Assert.Equal([true, false], after.OfType<ContextCompiled>().Select(static compiled => compiled.Compile!.Rebase));
        Assert.Empty(RequestPrefix.Problems([second, bench.Model.Requests[1]]));
        Assert.True(bench.Journal.Verify().IsValid, bench.Journal.Verify().Detail);
    }

    [Fact]
    public async Task The_large_arguments_of_a_file_change_get_an_artifact_and_are_replaced_by_a_reference_under_pressure()
    {
        string content = string.Concat(Enumerable.Range(0, 120).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line}: text that is written to the file\n")));
        string write = $$"""{"path":"out.txt","content":"{{content.Replace("\n", "\\n", StringComparison.Ordinal)}}","expectedSha256":"absent"}""";
        IReadOnlyList<ModelEvent>[] script =
        [
            ModelScript.Call(("w1", "write", write)),
            .. Enumerable.Range(1, 16).Select(static round => ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}"""))),
            ModelScript.Say("Done."),
        ];
        await using KernelBench bench = await KernelBench.CreateAsync(script);
        bench.Options = bench.Options with { Context = new CompilerOptions(SmallWindow) };
        bench.Catalog = SurfaceCatalog.OfP3();
        AddFiles(bench, 16);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it, then read them", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        // The write's own payload; under the pressure of the kept harness states (2026-12-11) older stretches are archived too.
        ArtifactRecorded payload = Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => artifact is { Kind: ArtifactKind.Payload, Tool: "write" });
        TurnModelResponded response = events.OfType<TurnModelResponded>().First();
        Assert.Equal(("write", "w1", 3L, response.TurnId), (payload.Tool, payload.Selector, payload.MessageSeq!.Value, payload.TurnId!.Value));

        // The call is sent as written first; once there is pressure, a reference stands where its content stood.
        ToolCallBlock first = bench.Model.Requests[1].Messages.OfType<AssistantMessage>().First().Blocks.OfType<ToolCallBlock>().Single();

        // The artifact is the stored arguments, byte for byte as the model was sent them.
        byte[] arguments = await ReceiptStore.ReadAsync(bench.Writer.Blobs, payload.Sha256, Ct);
        Assert.Equal(first.Arguments.GetRawText(), Encoding.UTF8.GetString(arguments));
        Assert.Equal(payload.Bytes, arguments.Length);
        ToolCallBlock later = bench.Model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Single(static call => string.Equals(call.Id, "w1", StringComparison.Ordinal));
        Assert.Equal(content, first.Arguments.GetProperty("content").GetString());
        Assert.Contains(events.OfType<ContextReduced>().SelectMany(static reduced => reduced.Entries), static entry => entry is { MessageSeq: 3, Rung: Rung.PayloadStub });
        Assert.False(later.Arguments.TryGetProperty("content", out _));
        Assert.Equal(
            ("out.txt", payload.ArtifactId.ToString(), payload.Bytes, Convert.ToHexStringLower(payload.Sha256.ToArray())),
            (later.Arguments.GetProperty("path").GetString(), later.Arguments.GetProperty("payloadArtifact").GetString(), later.Arguments.GetProperty("bytes").GetInt64(), later.Arguments.GetProperty("sha256").GetString()));
        Assert.Empty(Unpaired(bench.Model.Requests[^1]));
    }

    /// <summary>A bench whose model reads <paramref name="rounds"/> files of about 2.4 KiB, one per request, and then says it is done.</summary>
    private static async Task<KernelBench> ReadingAsync(int rounds, int window, params IReadOnlyList<ModelEvent>[] then)
    {
        IReadOnlyList<ModelEvent>[] script =
        [
            .. Enumerable.Range(1, rounds).Select(static round => ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}"""))),
            ModelScript.Say("Done."),
            .. then,
        ];
        KernelBench bench = await KernelBench.CreateAsync(script);
        bench.Options = bench.Options with { Context = new CompilerOptions(window) };

        // P3's tools: the windows are calibrated against their head (see SurfaceCatalog).
        bench.Catalog = SurfaceCatalog.OfP3();
        AddFiles(bench, rounds);
        return bench;
    }

    private static void AddFiles(KernelBench bench, int count)
    {
        for (int file = 1; file <= count; file++)
        {
            bench.Tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{file}.txt")] =
                string.Concat(Enumerable.Range(0, 40).Select(line => string.Create(CultureInfo.InvariantCulture, $"file {file} line {line}: text of an ordinary length, read by a tool\n")));
        }
    }

    /// <summary>The events of the batch that ends with the <c>turn.model_requested</c> at <paramref name="requested"/>: back to the event after the one before it that is not part of a compile.</summary>
    private static IEnumerable<EventPayload> BatchOf(IReadOnlyList<EventPayload> events, int requested)
    {
        int first = requested;
        // The archives a compile made are recorded in its batch too (audit 2026-12-02, X4).
        while (first > 0 && events[first - 1] is ContextCompiled or ContextReduced or ContextRebased or ArtifactRecorded { Tool: "context" })
        {
            first--;
        }

        return events.Skip(first).Take(requested - first + 1);
    }

    private static int Sum(RungCounts at) =>
        at.ResultStub + at.PayloadStub + at.ThinkingDropped + at.MetadataEvicted + at.RoundPruned + at.SegmentArchived + at.Summarised;

    /// <summary>The ids of tool calls without a result and of results without a call, in a request's history.</summary>
    private static IEnumerable<string> Unpaired(ModelRequest request)
    {
        string[] calls = [.. request.Messages.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Select(static call => call.Id)];
        string[] results = [.. request.Messages.OfType<ToolResultMessage>().Select(static result => result.ToolCallId)];
        return calls.Except(results, StringComparer.Ordinal).Concat(results.Except(calls, StringComparer.Ordinal));
    }

    private static string Text(ModelMessage message) => message switch
    {
        UserMessage user => user.Text,
        ToolResultMessage result => result.Content,
        _ => string.Empty,
    };
}
