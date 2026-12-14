using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The context rows of journal schema 4 (design spec §7.12, P4.4 contracts 19 and 20). The journal itself
/// keeps the durable promises of context virtualization: the messages of a conversation are recorded without a
/// gap and nothing is reduced that is not recorded (CV-8); a message's rung never decreases and no entry is
/// rewritten (CV-6); an artifact belongs to the session that recorded it; and nothing is recorded, reduced or
/// rebased except in the batch of the request that shows it.
/// </summary>
public sealed class ContextProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Receipt = Sha256Digest.Compute("receipt"u8);
    private static readonly Sha256Digest Text = Sha256Digest.Compute("the text the model saw"u8);
    private static readonly Sha256Digest Stub = Sha256Digest.Compute("the stub in its place"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request"u8);
    private static readonly Sha256Digest Key = Sha256Digest.Compute("configuration"u8);
    private static readonly Sha256Digest OtherKey = Sha256Digest.Compute("another configuration"u8);
    private static readonly ContextStats Stats = new(Messages: 4, HeadBytes: 900, HistoryBytes: 400, TailBytes: 12, EstimatedTokens: 440);
    private static readonly CompileReport Report = new(Key, 900, 400, 620, 483, 120, 4, 30, 55, 100, 0, 7, Rebase: false, new RungCounts(1, 0, 0, 0, 0, 0, 0));
    private static readonly RequestParts Parts = new(Text, Stub, Request, 8_192, ModelEffort.Medium, []);

    [Fact]
    public async Task A_result_artifact_is_the_stored_text_of_a_settled_operation_of_its_session()
    {
        OperationId operation = await SettledAsync();
        ArtifactId artifact = ArtifactId.New(Journal.Ids);

        AppendReceipt receipt = await Session.AppendAsync(Result(artifact, operation) with { FileReference = "file:src/a.cs@sha256:00", Lines = "1-40" });

        Assert.Equal(
            new ArtifactRow(artifact, Session.SessionId, ArtifactKind.Result, Text, 4096, "read", operation, TurnId: null, Selector: null, MessageSeq: 3, "file:src/a.cs@sha256:00", "1-40", receipt.LastSeq),
            await ArtifactAsync(artifact));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_result_artifact_is_refused_for_a_running_or_foreign_operation_and_a_second_time()
    {
        OperationId settled = await SettledAsync();
        OperationId running = await Session.StartNewOperationAsync();
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();
        await other.SucceedAsync(theirs, Receipt);
        ArtifactId artifact = ArtifactId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Result(artifact, running));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Result(artifact, theirs));
        await RejectedAsync(ErrorCodes.EntityNotFound, Result(artifact, new OperationId(404)));
        await Session.AppendAsync(Result(artifact, settled));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Result(artifact, settled));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Result(ArtifactId.New(Journal.Ids), settled));
    }

    [Fact]
    public async Task An_output_artifact_is_a_stream_of_a_settled_operation_and_a_payload_a_call_of_a_turn()
    {
        OperationId operation = await SettledAsync();
        TurnId turn = await StartTurnAsync();
        ArtifactId output = ArtifactId.New(Journal.Ids);
        ArtifactId payload = ArtifactId.New(Journal.Ids);

        await Session.AppendAsync(
            new ArtifactRecorded(output, ArtifactKind.Output, Text, 70_000, "shell", operation, Selector: "output"),
            new ArtifactRecorded(payload, ArtifactKind.Payload, Stub, 3000, "write", TurnId: turn, Selector: "call-1", MessageSeq: 2));

        ArtifactRow stream = (await ArtifactAsync(output))!;
        ArtifactRow arguments = (await ArtifactAsync(payload))!;
        Assert.Equal((ArtifactKind.Output, "output", operation, null), (stream.Kind, stream.Selector, stream.OperationId, stream.MessageSeq));
        Assert.Equal((ArtifactKind.Payload, "call-1", turn, 2L), (arguments.Kind, arguments.Selector, arguments.TurnId, arguments.MessageSeq));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_artifact_that_does_not_say_what_its_content_belongs_to_is_refused()
    {
        OperationId operation = await SettledAsync();
        OperationId running = await Session.StartNewOperationAsync();
        TurnId turn = await StartTurnAsync();
        ArtifactId id = ArtifactId.New(Journal.Ids);

        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { Kind = ArtifactKind.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { Bytes = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { Tool = string.Empty });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { Tool = "re\nad" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { FileReference = "two\nlines" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { Selector = "output" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { OperationId = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { MessageSeq = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Result(id, operation) with { MessageSeq = 0 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ArtifactRecorded(id, ArtifactKind.Output, Text, 1, "shell", operation));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ArtifactRecorded(id, ArtifactKind.Output, Text, 1, "shell", operation, Selector: "output", MessageSeq: 3));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ArtifactRecorded(id, ArtifactKind.Output, Text, 1, "shell", running, Selector: "output"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ArtifactRecorded(id, ArtifactKind.Payload, Stub, 1, "write", TurnId: turn, MessageSeq: 2));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ArtifactRecorded(id, ArtifactKind.Payload, Stub, 1, "write", TurnId: turn, Selector: "call-1"));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ArtifactRecorded(id, ArtifactKind.Payload, Stub, 1, "write", operation, turn, "call-1", 2));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ArtifactRecorded(id, ArtifactKind.Payload, Stub, 1, "write", TurnId: new TurnId(404), Selector: "call-1", MessageSeq: 2));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn), new SessionClosed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, Result(id, operation));
    }

    [Fact]
    public async Task A_reduction_is_recorded_with_the_request_that_shows_it_and_the_ledger_only_grows()
    {
        ArtifactId artifact = await ResultArtifactAsync();
        TurnId turn = await StartTurnAsync();

        AppendReceipt first = await Session.AppendAsync(
            Recorded(turn, from: 1, count: 5),
            new ContextReduced(turn, 1, [new ReducedMessage(2, Rung.ResultStub, Stub, artifact), new ReducedMessage(5, Rung.ThinkingDropped)]),
            Compiled(turn, 1));
        await AnswerAsync(turn, 1);
        AppendReceipt second = await Session.AppendAsync(new ContextReduced(turn, 2, [new ReducedMessage(2, Rung.MetadataEvicted, Stub, artifact)]), Compiled(turn, 2));

        Assert.Equal(
            [
                new LedgerRow(Session.SessionId, 2, new Seq(first.FirstSeq.Value + 1), Rung.ResultStub, Stub, artifact),
                new LedgerRow(Session.SessionId, 5, new Seq(first.FirstSeq.Value + 1), Rung.ThinkingDropped, StubDigest: null, ArtifactId: null),
                new LedgerRow(Session.SessionId, 2, second.FirstSeq, Rung.MetadataEvicted, Stub, artifact),
            ],
            await LedgerAsync());
        Assert.Equal(Key, (await SessionRowAsync()).ContextKey);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Only_a_recorded_message_can_be_reduced_and_a_rung_never_decreases_or_repeats()
    {
        TurnId turn = await StartTurnAsync();
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 1, new ReducedMessage(1, Rung.ResultStub)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, from: 1, count: 3), Reduced(turn, 1, new ReducedMessage(4, Rung.ResultStub)), Compiled(turn, 1));
        await Session.AppendAsync(Recorded(turn, from: 1, count: 4), Reduced(turn, 1, new ReducedMessage(3, Rung.MetadataEvicted)), Compiled(turn, 1));
        await AnswerAsync(turn, 1);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 2, new ReducedMessage(3, Rung.ResultStub)), Compiled(turn, 2));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 2, new ReducedMessage(3, Rung.MetadataEvicted)), Compiled(turn, 2));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 2, new ReducedMessage(4, Rung.ResultStub)), Reduced(turn, 2, new ReducedMessage(4, Rung.ResultStub)), Compiled(turn, 2));
        await Session.AppendAsync(Reduced(turn, 2, new ReducedMessage(3, Rung.RoundPruned)), Compiled(turn, 2));

        Assert.Equal([Rung.MetadataEvicted, Rung.RoundPruned], (await LedgerAsync()).Select(static row => row.Rung));
    }

    [Fact]
    public async Task A_malformed_reduction_is_refused()
    {
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();
        await other.SucceedAsync(theirs, Receipt);
        ArtifactId foreign = ArtifactId.New(Journal.Ids);
        await other.AppendAsync(Result(foreign, theirs));
        TurnId turn = await StartTurnAsync();
        ContextRecorded all = Recorded(turn, from: 1, count: ContextReduced.MaxEntries);

        await RejectedAsync(ErrorCodes.PayloadInvalid, all, new ContextReduced(turn, 1, []), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, Reduced(turn, 1, new ReducedMessage(0, Rung.ResultStub)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, Reduced(turn, 1, new ReducedMessage(2, Rung.Verbatim)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, Reduced(turn, 1, new ReducedMessage(2, Rung.Summarised)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, Reduced(turn, 1, new ReducedMessage(5, Rung.ResultStub), new ReducedMessage(2, Rung.ResultStub)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, Reduced(turn, 1, new ReducedMessage(2, Rung.ResultStub), new ReducedMessage(2, Rung.PayloadStub)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, all, new ContextReduced(turn, 1, [.. Enumerable.Range(1, ContextReduced.MaxEntries + 1).Select(static seq => new ReducedMessage(seq, Rung.ResultStub))]), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.EntityNotFound, all, Reduced(turn, 1, new ReducedMessage(2, Rung.ResultStub, Stub, new ArtifactId(404))), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.EntityNotFound, all, Reduced(turn, 1, new ReducedMessage(2, Rung.ResultStub, Stub, foreign)), Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.EntityNotFound, all, Reduced(new TurnId(404), 1, new ReducedMessage(2, Rung.ResultStub)), Compiled(turn, 1));
        await Session.AppendAsync(all, new ContextReduced(turn, 1, [.. Enumerable.Range(1, ContextReduced.MaxEntries).Select(static seq => new ReducedMessage(seq, Rung.ResultStub))]), Compiled(turn, 1));

        Assert.Equal(ContextReduced.MaxEntries, (await LedgerAsync()).Count);
    }

    [Fact]
    public async Task A_reduction_or_a_rebase_without_the_compile_of_its_request_in_the_same_batch_is_refused()
    {
        TurnId turn = await StartTurnAsync();
        await Session.AppendAsync(Recorded(turn, from: 1, count: 4), Compiled(turn, 1));
        await AnswerAsync(turn, 1);
        ContextReduced reduced = Reduced(turn, 2, new ReducedMessage(2, Rung.ResultStub));
        var rebased = new ContextRebased(turn, 2, RebaseReason.Pressure, 1, 900, 400);

        await RejectedAsync(ErrorCodes.PreconditionViolated, reduced);
        await RejectedAsync(ErrorCodes.PreconditionViolated, rebased);
        await RejectedAsync(ErrorCodes.PreconditionViolated, reduced, Compiled(turn, 3));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 3, new ReducedMessage(2, Rung.ResultStub)), Compiled(turn, 2));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Compiled(turn, 2), reduced);
        await Session.AppendAsync(rebased, reduced, Compiled(turn, 2), new TurnModelRequested(turn, 2, Request));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 2, new ReducedMessage(3, Rung.ResultStub)));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.Cancelled));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 3, new ReducedMessage(3, Rung.ResultStub)), Compiled(turn, 3));

        Assert.Single(await LedgerAsync());
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_request_is_compiled_under_the_session_key_and_a_changed_key_is_a_rebase_that_starts_the_ledger_again()
    {
        TurnId turn = await StartTurnAsync();
        await Session.AppendAsync(Recorded(turn, from: 1, count: 4), Reduced(turn, 1, new ReducedMessage(2, Rung.RoundPruned)), Compiled(turn, 1));
        await AnswerAsync(turn, 1);

        await RejectedAsync(ErrorCodes.PreconditionViolated, Compiled(turn, 2) with { Compile = Report with { Key = OtherKey } });
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextRebased(turn, 2, RebaseReason.ConfigurationChanged, 0, 900, 400, Key), Compiled(turn, 2));
        AppendReceipt rebase = await Session.AppendAsync(
            new ContextRebased(turn, 2, RebaseReason.ConfigurationChanged, 0, 900, 400, OtherKey),
            Reduced(turn, 2, new ReducedMessage(2, Rung.ResultStub)),
            Compiled(turn, 2) with { Compile = Report with { Key = OtherKey, Rebase = true } });
        SessionRow row = await SessionRowAsync();
        await AnswerAsync(turn, 2);
        await RejectedAsync(ErrorCodes.PreconditionViolated, Reduced(turn, 3, new ReducedMessage(2, Rung.ResultStub)), Compiled(turn, 3) with { Compile = Report with { Key = OtherKey } });

        Assert.Equal((OtherKey, rebase.FirstSeq), (row.ContextKey, row.LedgerSeq));
        Assert.Equal([Rung.RoundPruned, Rung.ResultStub], (await LedgerAsync()).Select(static entry => entry.Rung));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_rebase_says_why_and_names_a_key_exactly_when_the_key_is_why()
    {
        TurnId turn = await StartTurnAsync();
        var rebased = new ContextRebased(turn, 1, RebaseReason.Pressure, 3, 900, 400);

        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { Reason = RebaseReason.None }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { FirstChangedIndex = -1 }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { TokensBefore = -1 }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { TokensAfter = -1 }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { Key = Key }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { Reason = RebaseReason.Resumed }, Compiled(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, rebased with { Reason = RebaseReason.ConfigurationChanged }, Compiled(turn, 1));
        await Session.AppendAsync(Recorded(turn, from: 1, count: 1), rebased with { Reason = RebaseReason.Resumed, Key = Key }, Compiled(turn, 1));
        await AnswerAsync(turn, 1);
        await Session.AppendAsync(rebased with { Request = 2, Reason = RebaseReason.CompactionActivated }, Compiled(turn, 2));

        Assert.Equal(Key, (await SessionRowAsync()).ContextKey);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_compiled_request_names_its_parts_or_none_and_a_marker_stands_before_a_recorded_message()
    {
        TurnId turn = await StartTurnAsync();
        ContextRecorded four = Recorded(turn, from: 1, count: 4);
        var catalog = new MarkerRecord(MarkerKind.Catalog, 2, Stub, "3:8123");

        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1) with { Parts = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1) with { Compile = null });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1) with { Compile = Report with { Headroom = -1 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1) with { Compile = Report with { AtRung = new RungCounts(0, 0, 0, 0, -1, 0, 0) } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1) with { Parts = Parts with { MaxOutputTokens = 0 } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [catalog with { BeforeSeq = 5 }] } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [catalog with { BeforeSeq = 0 }] } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [catalog with { Kind = MarkerKind.None }] } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [catalog with { State = string.Empty }] } });
        // One catalog marker for each pruned stretch (audit 2026-12-02, V16), never two at one place; one custody marker and one summary at most.
        // This test rejected two catalog markers at two places while there was one marker for all stretches.
        var custody = new MarkerRecord(MarkerKind.Custody, 1, Text, "1-1");
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [catalog, catalog with { State = "4:1" }] } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [custody, custody with { BeforeSeq = 3 }] } });
        await RejectedAsync(ErrorCodes.PayloadInvalid, four, Compiled(turn, 1) with { Parts = Parts with { Markers = [new MarkerRecord(MarkerKind.Summary, 1, Text, "a"), new MarkerRecord(MarkerKind.Summary, 2, Text, "b")] } });
        await Session.AppendAsync(four, Compiled(turn, 1) with { Parts = Parts with { Markers = [new MarkerRecord(MarkerKind.Summary, 1, Text, "art"), custody, catalog, catalog with { BeforeSeq = 3, State = "3-3 art_x" }] } });
        await AnswerAsync(turn, 1);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 2, Request, Stats));

        Assert.Equal(Key, (await SessionRowAsync()).ContextKey);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task The_ledger_the_artifacts_and_the_recorded_count_survive_a_restart_and_are_what_the_events_imply()
    {
        ArtifactId artifact = await ResultArtifactAsync();
        TurnId turn = await StartTurnAsync();
        await Session.AppendAsync(Recorded(turn, from: 1, count: 3), Reduced(turn, 1, new ReducedMessage(2, Rung.ResultStub, Stub, artifact)), Compiled(turn, 1), new TurnModelRequested(turn, 1, Request));
        IReadOnlyList<LedgerRow> before = await LedgerAsync();

        await ReopenAsync();

        Assert.Equal(before, await LedgerAsync());
        Assert.Equal(artifact, (await ArtifactAsync(artifact))!.ArtifactId);
        SessionRow row = await SessionRowAsync();
        Assert.Equal((Key, 3L), (row.ContextKey, row.ContextMessages));
        await using JournalReader reader = Journal.OpenReader();
        JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);
        Assert.Equal((1, 1), (statistics.Artifacts, statistics.LedgerEntries));
        JournalAssert.Valid(Journal);
    }

    private static ArtifactRecorded Result(ArtifactId artifact, OperationId operation) =>
        new(artifact, ArtifactKind.Result, Text, 4096, "read", operation, MessageSeq: 3);

    private static ContextRecorded Recorded(TurnId turn, int from, int count) =>
        new(turn, [.. Enumerable.Range(from, count).Select(static seq => new RecordedMessage(seq, Text, 120))]);

    private static ContextReduced Reduced(TurnId turn, int request, params ReducedMessage[] entries) => new(turn, request, entries);

    private static ContextCompiled Compiled(TurnId turn, int request) => new(turn, request, Request, Stats, Report, Parts);

    /// <summary>The request leaves and is answered; the answer joins the recorded conversation in the batch of its response.</summary>
    private async Task AnswerAsync(TurnId turn, int request) =>
        await Session.AppendAsync(
            new TurnModelRequested(turn, request, Request),
            Responded(turn, request),
            Recorded(turn, from: (int)(await SessionRowAsync()).ContextMessages + 1, count: 1));

    private static TurnModelResponded Responded(TurnId turn, int request) =>
        new(turn, request, Receipt, ResponseBytes: 512, InputTokens: 120, OutputTokens: 14, StopReason.ToolUse);

    private async Task<OperationId> SettledAsync()
    {
        OperationId operation = await Session.StartNewOperationAsync();
        await Session.SucceedAsync(operation, Receipt);
        return operation;
    }

    private async Task<ArtifactId> ResultArtifactAsync()
    {
        ArtifactId artifact = ArtifactId.New(Journal.Ids);
        await Session.AppendAsync(Result(artifact, await SettledAsync()));
        return artifact;
    }

    private async Task<TurnId> StartTurnAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Text, 6, Text, Session.Policy));
        return turn;
    }

    private async Task<ArtifactRow?> ArtifactAsync(ArtifactId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindArtifactAsync(id, Ct);
    }

    private async Task<IReadOnlyList<LedgerRow>> LedgerAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListLedgerAsync(Session.SessionId, Ct);
    }
}
