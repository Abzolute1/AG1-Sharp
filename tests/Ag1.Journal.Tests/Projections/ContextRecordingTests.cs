using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The recording of a conversation in journal schema 4 (design spec §7.12.5, CV-8): a message is recorded
/// when it is produced, in order and without a gap; once a session records its conversation, a turn start and
/// a model response are accepted only together with the recording of their message; a request that names its
/// parts is compiled only from a recorded conversation; and a session that made requests before it recorded
/// anything gets its replay boundary exactly once, where the recording begins.
/// </summary>
public sealed class ContextRecordingTests : OpenJournalTest
{
    private static readonly Sha256Digest Receipt = Sha256Digest.Compute("receipt"u8);
    private static readonly Sha256Digest Text = Sha256Digest.Compute("the text the model saw"u8);
    private static readonly Sha256Digest Stub = Sha256Digest.Compute("the stub in its place"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request"u8);
    private static readonly Sha256Digest Key = Sha256Digest.Compute("configuration"u8);
    private static readonly ContextStats Stats = new(Messages: 4, HeadBytes: 900, HistoryBytes: 400, TailBytes: 12, EstimatedTokens: 440);
    private static readonly CompileReport Report = new(Key, 900, 400, 620, 483, 120, 4, 30, 55, 100, 0, 7, Rebase: false, new RungCounts(1, 0, 0, 0, 0, 0, 0));
    private static readonly RequestParts Parts = new(Text, Stub, Request, 8_192, ModelEffort.Medium, []);
    [Fact]
    public async Task The_messages_of_a_conversation_are_recorded_in_order_without_a_gap_while_a_turn_is_open()
    {
        TurnId turn = TurnId.New(Journal.Ids);

        // A message is recorded when it is produced: the first with the event that starts its turn.
        await RejectedAsync(ErrorCodes.EntityNotFound, Recorded(turn, from: 1, count: 1));
        await Session.AppendAsync(new TurnStarted(turn, Text, 6, Text, Session.Policy), Recorded(turn, from: 1, count: 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, from: 3, count: 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, from: 1, count: 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextRecorded(turn, []));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextRecorded(turn, [new RecordedMessage(2, Text, 0)]));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextRecorded(turn, [new RecordedMessage(2, Text, 9), new RecordedMessage(4, Text, 9)]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Recorded(turn, from: 2, count: ContextRecorded.MaxEntries + 1));
        await Session.AppendAsync(Compiled(turn, 1), new TurnModelRequested(turn, 1, Request));
        await Session.AppendAsync(Responded(turn, 1), Recorded(turn, from: 2, count: 1));
        await Session.AppendAsync(Recorded(turn, from: 3, count: 2));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, from: 5, count: 1));

        Assert.Equal(4, (await SessionRowAsync()).ContextMessages);
        await ReopenAsync();
        Assert.Equal(4, (await SessionRowAsync()).ContextMessages);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_owner_update_is_one_recorded_message_only_at_the_boundary_after_an_answer()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Text, 6, Text, Session.Policy), Recorded(turn, from: 1, count: 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 2, 1) with { SteeredAfter = 0 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 2, 1) with { SteeredAfter = 1 });
        await Session.AppendAsync(Compiled(turn, 1), new TurnModelRequested(turn, 1, Request));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 2, 1) with { SteeredAfter = 1 });
        await Session.AppendAsync(Responded(turn, 1), Recorded(turn, 2, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 3, 2) with { SteeredAfter = 1 });
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 3, 1) with { SteeredAfter = 2 });
        await Session.AppendAsync(Recorded(turn, 3, 1) with { SteeredAfter = 1 });
        await Session.AppendAsync(Compiled(turn, 2), new TurnModelRequested(turn, 2, Request));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(turn, 4, 1) with { SteeredAfter = 1 });
        await Session.AppendAsync(Responded(turn, 2), Recorded(turn, 4, 1));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await ReopenAsync();
        Assert.Equal(4, (await SessionRowAsync()).ContextMessages);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Once_a_conversation_is_recorded_a_turn_start_and_an_answer_are_accepted_only_with_their_recording()
    {
        TurnId first = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(first, Text, 6, Text, Session.Policy), Recorded(first, from: 1, count: 1));
        await Session.AppendAsync(Compiled(first, 1), new TurnModelRequested(first, 1, Request));

        // The answer of a response is worded when the response is journaled, never later.
        await RejectedAsync(ErrorCodes.PreconditionViolated, Responded(first, 1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Recorded(first, from: 2, count: 1), Responded(first, 1));
        await Session.AppendAsync(Responded(first, 1), Recorded(first, from: 2, count: 1));
        await Session.AppendAsync(new TurnEnded(first, TurnOutcome.EndTurn));

        // And so is the prompt of every later turn.
        TurnId second = TurnId.New(Journal.Ids);
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnStarted(second, Text, 6, Text, Session.Policy));
        await Session.AppendAsync(new TurnStarted(second, Text, 6, Text, Session.Policy), Recorded(second, from: 3, count: 1));

        // A request of a recorded conversation names its parts; the form of journal schema 3 is refused from here on.
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(second, 1, Request, Stats));
        await Session.AppendAsync(Compiled(second, 1));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_request_that_names_its_parts_is_compiled_only_from_a_recorded_conversation()
    {
        TurnId turn = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, Compiled(turn, 1));
        await Session.AppendAsync(Recorded(turn, from: 1, count: 1), Compiled(turn, 1));

        Assert.Equal(1, (await SessionRowAsync()).ContextMessages);
    }

    [Fact]
    public async Task A_request_sent_with_project_instructions_names_their_file_and_size()
    {
        // The project's instructions of 2026-12-10: an optional member, absent from every older request.
        TurnId turn = await StartTurnAsync();
        await Session.AppendAsync(Recorded(turn, from: 1, count: 1));

        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1, new InstructionsRecord(string.Empty, Text, 10, Cut: false)));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Compiled(turn, 1, new InstructionsRecord("AGENTS.md", Text, 0, Cut: false)));
        await Session.AppendAsync(Compiled(turn, 1, new InstructionsRecord("AGENTS.md", Text, 20_000, Cut: true)));

        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_replay_boundary_stands_once_where_the_recording_of_an_older_session_begins()
    {
        // A session of journal schema 3: a turn with a request and nothing recorded.
        TurnId old = await StartTurnAsync();
        await Session.AppendAsync(new ContextCompiled(old, 1, Request, Stats), new TurnModelRequested(old, 1, Request));
        await Session.AppendAsync(new TurnEnded(old, TurnOutcome.EndTurn));
        TurnId turn = await StartTurnAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextMigrated(turn, 1));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextMigrated(turn, 0), Recorded(turn, from: 1, count: 3));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextMigrated(old, 1), Recorded(turn, from: 1, count: 3));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ContextMigrated(new TurnId(404), 1), Recorded(turn, from: 1, count: 3));
        await Session.AppendAsync(new ContextMigrated(turn, 1), Recorded(turn, from: 1, count: 3));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextMigrated(turn, 1), Recorded(turn, from: 4, count: 1));

        Assert.Equal(3, (await SessionRowAsync()).ContextMessages);
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }

    private static ContextRecorded Recorded(TurnId turn, int from, int count) =>
        new(turn, [.. Enumerable.Range(from, count).Select(static seq => new RecordedMessage(seq, Text, 120))]);

    private static ContextCompiled Compiled(TurnId turn, int request, InstructionsRecord? instructions = null) =>
        new(turn, request, Request, Stats, Report, Parts with { Instructions = instructions });

    private static TurnModelResponded Responded(TurnId turn, int request) =>
        new(turn, request, Receipt, ResponseBytes: 512, InputTokens: 120, OutputTokens: 14, StopReason.ToolUse);

    private async Task<TurnId> StartTurnAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Text, 6, Text, Session.Policy));
        return turn;
    }
}
