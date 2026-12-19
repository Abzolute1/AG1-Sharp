using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The turn rows of journal schema 3 (design spec P3.4 contracts 6, 7 and 11): a session has one open turn at
/// most, and every model request of a turn is compiled, then sent, then answered.
/// </summary>
public sealed class TurnProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest First = Sha256Digest.Compute("request 1"u8);
    private static readonly Sha256Digest Second = Sha256Digest.Compute("request 2"u8);
    private static readonly Sha256Digest Answer = Sha256Digest.Compute("response"u8);
    private static readonly ContextStats Stats = new(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240);

    [Fact]
    public async Task A_completed_image_is_atomic_and_never_opens_a_language_model_request()
    {
        var image = new SessionImageCreated(TurnId.New(Journal.Ids), Prompt, Answer, 512, 512, Edited: false);
        await RejectedAsync(ErrorCodes.PayloadInvalid, image with { Width = 0 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, image with { Width = int.MaxValue });
        await RejectedAsync(ErrorCodes.PayloadInvalid, image with { Width = 1536, Height = 1536 });
        await Session.AppendAsync(image);
        TurnRow row = await TurnAsync(image.TurnId);
        Assert.Equal(TurnState.Ended, row.State);
        Assert.Equal(TurnOutcome.EndTurn, row.Outcome);
        Assert.Equal(row.StartedSeq, row.EndedSeq);
        Assert.Equal(0, row.Requests);
        Assert.Null(await OpenTurnAsync());
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, image);
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Started(image.TurnId));
        TurnId text = await StartAsync();
        await RejectedAsync(ErrorCodes.PreconditionViolated, image with { TurnId = TurnId.New(Journal.Ids) });
        await Session.AppendAsync(new TurnEnded(text, TurnOutcome.EndTurn), new SessionClosed());
        await RejectedAsync(ErrorCodes.PreconditionViolated, image with { TurnId = TurnId.New(Journal.Ids) });
    }

    [Fact]
    public async Task Auxiliary_usage_must_belong_to_the_right_stage_of_the_conversation()
    {
        TurnId turn = await StartAsync();
        var ordinary = new ModelUsageRecorded(turn, 1, "provider", "model", "2026-12-19", 12, 0, 0, 0, 3, 0);
        ModelUsageRecorded summary = ordinary with { Source = ModelUsageSource.Summary };
        ModelUsageRecorded interrupted = ordinary with { Source = ModelUsageSource.Interrupted };
        ModelUsageRecorded decision = ordinary with { Source = ModelUsageSource.Decision };

        await RejectedAsync(ErrorCodes.PreconditionViolated, ordinary);
        await RejectedAsync(ErrorCodes.PreconditionViolated, decision);
        await RejectedAsync(ErrorCodes.PreconditionViolated, summary with { Request = 2 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, interrupted);
        await Session.AppendAsync(summary, summary);
        Assert.Equal(0, (await TurnAsync(turn)).Requests);

        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, summary);
        await RejectedAsync(ErrorCodes.PreconditionViolated, interrupted);
        await Session.AppendAsync(new TurnModelRequested(turn, 1, First));
        await Session.AppendAsync(interrupted);
        await RejectedAsync(ErrorCodes.PreconditionViolated, ordinary);
        await Session.AppendAsync(Responded(turn, 1), ordinary);
        await RejectedAsync(ErrorCodes.PreconditionViolated, interrupted);
        await RejectedAsync(ErrorCodes.PreconditionViolated, summary);

        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await Session.AppendAsync(decision);
        await RejectedAsync(ErrorCodes.PreconditionViolated, summary with { Request = 2 });
        Assert.Equal(1, (await TurnAsync(turn)).Requests);
    }

    [Fact]
    public async Task Starting_a_turn_inserts_an_open_row_with_no_request()
    {
        TurnId turn = await StartAsync();

        TurnRow row = await TurnAsync(turn);
        Seq started = (await JournalAssert.HeadAsync(Journal)).Seq;
        Assert.Equal(
            new TurnRow(turn, Session.SessionId, TurnState.Open, Outcome: null, Requests: 0, PendingRequest: null, PendingDigest: null, PendingSent: false, started, EndedSeq: null),
            row);
        Assert.Equal(row, await OpenTurnAsync());
    }

    [Fact]
    public async Task A_request_is_compiled_then_sent_then_answered()
    {
        TurnId turn = await StartAsync();

        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats));
        TurnRow compiled = await TurnAsync(turn);
        await Session.AppendAsync(new TurnModelRequested(turn, 1, First));
        TurnRow sent = await TurnAsync(turn);
        await Session.AppendAsync(Responded(turn, 1));
        TurnRow answered = await TurnAsync(turn);

        Assert.Equal((0, 1, First, false), (compiled.Requests, compiled.PendingRequest, compiled.PendingDigest, compiled.PendingSent));
        Assert.Equal((0, 1, First, true), (sent.Requests, sent.PendingRequest, sent.PendingDigest, sent.PendingSent));
        Assert.Equal((1, null, null, false), (answered.Requests, answered.PendingRequest, answered.PendingDigest, answered.PendingSent));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_turn_of_several_requests_ends_with_its_outcome()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats), new TurnModelRequested(turn, 1, First));
        await Session.AppendAsync(Responded(turn, 1, StopReason.ToolUse));
        await Session.AppendAsync(new ContextCompiled(turn, 2, Second, Stats), new TurnModelRequested(turn, 2, Second));

        AppendReceipt end = await Session.AppendAsync(Responded(turn, 2), new TurnEnded(turn, TurnOutcome.EndTurn));

        TurnRow row = await TurnAsync(turn);
        Assert.Equal((TurnState.Ended, TurnOutcome.EndTurn, 2, end.LastSeq), (row.State, row.Outcome, row.Requests, row.EndedSeq));
        Assert.Null(await OpenTurnAsync());
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_turn_may_end_while_a_request_is_outstanding_and_the_row_says_so()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats), new TurnModelRequested(turn, 1, First));

        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.Cancelled));

        TurnRow row = await TurnAsync(turn);
        Assert.Equal((TurnState.Ended, TurnOutcome.Cancelled, 0, 1, true), (row.State, row.Outcome, row.Requests, row.PendingRequest, row.PendingSent));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_session_has_at_most_one_open_turn_and_a_turn_id_is_used_once()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Started(turn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Started(TurnId.New(Journal.Ids)));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.Cancelled));
        await RejectedAsync(ErrorCodes.EntityAlreadyExists, Started(turn));
        TurnId next = await StartAsync();

        Assert.Equal(next, (await OpenTurnAsync())!.TurnId);
    }

    [Fact]
    public async Task Requests_are_numbered_from_one_and_only_one_is_outstanding()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 0, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 2, First, Stats));
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 2, Second, Stats));
    }

    [Fact]
    public async Task Only_the_request_that_was_compiled_last_can_be_sent_and_only_once()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnModelRequested(turn, 1, First));
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnModelRequested(turn, 1, Second));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnModelRequested(turn, 2, First));
        await Session.AppendAsync(new TurnModelRequested(turn, 1, First));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnModelRequested(turn, 1, First));
    }

    [Fact]
    public async Task A_response_answers_only_the_request_that_was_sent()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Responded(turn, 1));
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Responded(turn, 1));
        await Session.AppendAsync(new TurnModelRequested(turn, 1, First));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Responded(turn, 2));
        await Session.AppendAsync(Responded(turn, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Responded(turn, 1));
    }

    [Fact]
    public async Task An_ended_turn_accepts_nothing_more_and_an_unknown_turn_nothing_at_all()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.RequestLimit));
        var unknown = new TurnId(77);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 1, First, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ContextCompiled(unknown, 1, First, Stats));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TurnModelRequested(unknown, 1, First));
        await RejectedAsync(ErrorCodes.EntityNotFound, Responded(unknown, 1));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TurnEnded(unknown, TurnOutcome.EndTurn));
    }

    [Fact]
    public async Task A_turn_belongs_to_the_session_that_started_it()
    {
        TurnId turn = await StartAsync();
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        TurnId theirs = TurnId.New(Journal.Ids);

        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => other.AppendAsync(new ContextCompiled(turn, 1, First, Stats)));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.PreconditionViolated, () => other.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn)));
        await JournalAssert.RejectedAsync(Journal, ErrorCodes.EntityAlreadyExists, () => other.AppendAsync(Started(turn)));
        await other.AppendAsync(new TurnStarted(theirs, Prompt, 6, Surface, other.Policy));

        await using JournalReader reader = Journal.OpenReader();
        Assert.Equal(turn, (await reader.FindOpenTurnAsync(Session.SessionId, Ct))!.TurnId);
        Assert.Equal(theirs, (await reader.FindOpenTurnAsync(other.SessionId, Ct))!.TurnId);
    }

    [Fact]
    public async Task A_suspended_session_starts_no_turn_but_the_one_it_has_can_still_end()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new SessionSuspended(SuspendReason.Bug));

        await RejectedAsync(ErrorCodes.PreconditionViolated, Started(TurnId.New(Journal.Ids)));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.Failed));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Started(TurnId.New(Journal.Ids)));

        Assert.Equal(TurnOutcome.Failed, (await TurnAsync(turn)).Outcome);
    }

    [Fact]
    public async Task Malformed_turn_records_are_refused()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new ContextCompiled(turn, 1, First, Stats), new TurnModelRequested(turn, 1, First));

        await RejectedAsync(ErrorCodes.PayloadInvalid, Responded(turn, 1) with { ResponseBytes = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Responded(turn, 1) with { InputTokens = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Responded(turn, 1) with { OutputTokens = -1 });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Responded(turn, 1) with { Stop = StopReason.None });
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnEnded(turn, TurnOutcome.None));
        await Session.AppendAsync(Responded(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextCompiled(turn, 2, Second, Stats with { TailBytes = -1 }));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextCompiled(turn, 2, Second, Stats with { Messages = -1 }));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Started(TurnId.New(Journal.Ids)) with { PromptBytes = -1 });
    }

    [Fact]
    public async Task A_session_is_untainted_until_outside_content_comes_in_and_tainted_from_then_on()
    {
        bool before = (await SessionRowAsync()).Tainted;
        OperationId operation = await Session.StartNewOperationAsync();

        await Session.AppendAsync(new SessionTainted("file:outside-workspace", operation));
        await Session.AppendAsync(new SessionTainted("web"));
        bool after = (await SessionRowAsync()).Tainted;
        await ReopenAsync();

        Assert.False(before);
        Assert.True(after);
        Assert.True((await SessionRowAsync()).Tainted);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_suspended_session_can_still_be_tainted_and_a_closed_one_cannot()
    {
        await Session.AppendAsync(new SessionSuspended(SuspendReason.Bug));

        await Session.AppendAsync(new SessionTainted("web"));
        await Session.AppendAsync(new SessionClosed());

        Assert.True((await SessionRowAsync()).Tainted);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SessionTainted("web"));
    }

    [Fact]
    public async Task A_taint_names_its_source_and_an_operation_of_its_own_session()
    {
        SessionScript other = await SessionScript.CreateAsync(Writer, Journal.Ids, Journal.Clock);
        OperationId theirs = await other.StartNewOperationAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new SessionTainted(" "));
        await RejectedAsync(ErrorCodes.EntityNotFound, new SessionTainted("web", new OperationId(77)));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new SessionTainted("web", theirs));

        Assert.False((await SessionRowAsync()).Tainted);
    }

    private TurnStarted Started(TurnId turn) => new(turn, Prompt, 6, Surface, Session.Policy);

    private static TurnModelResponded Responded(TurnId turn, int request, StopReason stop = StopReason.EndTurn) =>
        new(turn, request, Answer, ResponseBytes: 512, InputTokens: 120, OutputTokens: 14, stop);

    private async Task<TurnId> StartAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(Started(turn));
        return turn;
    }

    private async Task<TurnRow> TurnAsync(TurnId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindTurnAsync(id, Ct))!;
    }

    private async Task<TurnRow?> OpenTurnAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.FindOpenTurnAsync(Session.SessionId, Ct);
    }
}
