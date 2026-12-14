using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Retry;

/// <summary>
/// The projection's checks of a retry and a discarded answer (P5.4 contract 9; plan revision 64,
/// design notes C5): both name the turn's own request, compiled and sent, and neither
/// changes a row.
/// </summary>
public sealed class RetryProjectionTests : OpenJournalTest
{
    private const string Busy = "AG1-PRV-017";

    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request 1"u8);
    private static readonly Sha256Digest Partial = Sha256Digest.Compute("partial"u8);
    private static readonly Sha256Digest Answer = Sha256Digest.Compute("response"u8);
    private static readonly ContextStats Stats = new(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240);

    [Fact]
    public async Task A_sent_request_is_retried_three_times_and_then_answered_and_no_row_changes_meanwhile()
    {
        TurnId turn = await SentAsync();
        TurnRow sent = await TurnAsync(turn);

        await Session.AppendAsync(new TurnResponseDiscarded(turn, 1, 1, Partial, 96), new TurnRetryScheduled(turn, 1, 2, 741, ErrorClass.Transient, Busy));
        await Session.AppendAsync(new TurnRetryScheduled(turn, 1, 3, 0, ErrorClass.Transient, Busy));
        await Session.AppendAsync(new TurnResponseDiscarded(turn, 1, 3, Partial, 0), new TurnRetryScheduled(turn, 1, 4, 300_000, ErrorClass.Transient, Busy));
        TurnRow retried = await TurnAsync(turn);
        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn));

        Assert.Equal(sent, retried);
        Assert.Equal((1, (int?)null), ((await TurnAsync(turn)).Requests, (await TurnAsync(turn)).PendingRequest));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Only_the_turns_own_request_once_sent_can_be_retried_or_have_its_answer_discarded()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnRetryScheduled(turn, 1, 2, 10, ErrorClass.Transient, Busy));
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnRetryScheduled(turn, 1, 2, 10, ErrorClass.Transient, Busy));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnResponseDiscarded(turn, 1, 1, Partial, 96));
        await Session.AppendAsync(new TurnModelRequested(turn, 1, Request));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnRetryScheduled(turn, 2, 2, 10, ErrorClass.Transient, Busy));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnResponseDiscarded(turn, 2, 1, Partial, 96));
        await RejectedAsync(ErrorCodes.EntityNotFound, new TurnRetryScheduled(TurnId.New(Journal.Ids), 1, 2, 10, ErrorClass.Transient, Busy));
        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnRetryScheduled(turn, 1, 2, 10, ErrorClass.Transient, Busy));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnResponseDiscarded(turn, 1, 1, Partial, 96));
    }

    [Theory]
    [InlineData(1, 10, ErrorClass.Transient, Busy)]
    [InlineData(5, 10, ErrorClass.Transient, Busy)]
    [InlineData(2, -1, ErrorClass.Transient, Busy)]
    [InlineData(2, 10, ErrorClass.External, Busy)]
    [InlineData(2, 10, ErrorClass.Capacity, Busy)]
    [InlineData(2, 10, ErrorClass.Transient, "busy")]
    [InlineData(2, 10, ErrorClass.Transient, "")]
    public async Task A_retry_is_of_a_transient_failure_its_attempt_is_two_to_four_and_its_wait_not_negative(int attempt, int delayMs, ErrorClass errorClass, string code)
    {
        TurnId turn = await SentAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnRetryScheduled(turn, 1, attempt, delayMs, errorClass, code));
    }

    [Fact]
    public async Task A_context_overflow_is_recorded_as_attempt_two_without_a_wait_and_opens_the_request_to_be_compiled_again_under_its_number()
    {
        // Audit 2026-12-02, V5: the refused request is compacted and compiled again, once, never sent again as it was.
        TurnId turn = await SentAsync();
        Sha256Digest again = Sha256Digest.Compute("request 1, compacted"u8);

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 1, again, Stats));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnRetryScheduled(turn, 1, 3, 0, ErrorClass.Capacity, "AG1-PRV-018"));
        await Session.AppendAsync(new TurnRetryScheduled(turn, 1, 2, 0, ErrorClass.Capacity, "AG1-PRV-018"));
        Assert.Equal(((int?)null, false), ((await TurnAsync(turn)).PendingRequest, (await TurnAsync(turn)).PendingSent));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new TurnModelRequested(turn, 1, Request));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCompiled(turn, 2, again, Stats));
        await Session.AppendAsync(new ContextCompiled(turn, 1, again, Stats), new TurnModelRequested(turn, 1, again));
        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn));

        Assert.Equal(1, (await TurnAsync(turn)).Requests);
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(0, 96)]
    [InlineData(4, 96)]
    [InlineData(1, -1)]
    public async Task A_discarded_answer_is_of_an_attempt_another_follows_and_its_size_is_not_negative(int attempt, long bytes)
    {
        TurnId turn = await SentAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnResponseDiscarded(turn, 1, attempt, Partial, bytes));
    }

    private async Task<TurnId> StartAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        return turn;
    }

    private async Task<TurnId> SentAsync()
    {
        TurnId turn = await StartAsync();
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats), new TurnModelRequested(turn, 1, Request));
        return turn;
    }

    private async Task<TurnRow> TurnAsync(TurnId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindTurnAsync(id, Ct))!;
    }
}
