using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Tokens;

/// <summary>
/// The projection's checks of a change of calibration factor and of a seed (P5.4 contract 10; plan revision 65,
/// design notes C4): a factor stands in the batch of the compile that uses it, so the open
/// turn is about to compile exactly that request, and is within contract 10's clamp; a seed stands before the turn's first
/// compile, with two counts above 0; neither changes a row.
/// </summary>
public sealed class CalibrationProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request"u8);
    private static readonly Sha256Digest Answer = Sha256Digest.Compute("response"u8);
    private static readonly ContextStats Stats = new(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240);

    [Fact]
    public async Task A_factor_stands_before_the_compile_of_its_request_and_changes_no_row()
    {
        TurnId turn = await StartAsync();
        TurnRow started = await TurnAsync(turn);

        await Session.AppendAsync(new ContextCalibrated(turn, 1, ContextCalibrated.MinFactor));
        Assert.Equal(started, await TurnAsync(turn));
        await Session.AppendAsync(new ContextCalibrated(turn, 1, 11_500), new ContextCompiled(turn, 1, Request, Stats), new TurnModelRequested(turn, 1, Request));
        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.ToolUse));
        await Session.AppendAsync(new ContextCalibrated(turn, 2, ContextCalibrated.MaxFactor), new ContextCompiled(turn, 2, Request, Stats));

        Assert.Equal((1, (int?)2), ((await TurnAsync(turn)).Requests, (await TurnAsync(turn)).PendingRequest));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task Only_the_request_the_open_turn_compiles_next_can_have_a_factor()
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrated(turn, 2, 11_500));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrated(turn, 0, 11_500));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ContextCalibrated(TurnId.New(Journal.Ids), 1, 11_500));
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrated(turn, 1, 11_500));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrated(turn, 2, 11_500));
        await Session.AppendAsync(new TurnModelRequested(turn, 1, Request), new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrated(turn, 2, 11_500));
    }

    [Theory]
    [InlineData(ContextCalibrated.MinFactor - 1)]
    [InlineData(ContextCalibrated.MaxFactor + 1)]
    [InlineData(0)]
    [InlineData(-10_000)]
    public async Task A_factor_is_within_one_half_and_two(int factor)
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextCalibrated(turn, 1, factor));
    }

    [Fact]
    public async Task A_seed_stands_before_the_turn_compiles_its_first_request_and_changes_no_row()
    {
        TurnId turn = await StartAsync();
        TurnRow started = await TurnAsync(turn);

        await Session.AppendAsync(new ContextCalibrationSeeded(turn, 13, 10));
        Assert.Equal(started, await TurnAsync(turn));
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrationSeeded(turn, 13, 10));
        await Session.AppendAsync(new TurnModelRequested(turn, 1, Request), new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.ToolUse));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new ContextCalibrationSeeded(turn, 13, 10));
        await RejectedAsync(ErrorCodes.EntityNotFound, new ContextCalibrationSeeded(TurnId.New(Journal.Ids), 13, 10));
        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(13, 0)]
    [InlineData(-1, 10)]
    [InlineData(13, -1)]
    public async Task A_seed_has_two_counts_above_zero(int exact, int estimated)
    {
        TurnId turn = await StartAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new ContextCalibrationSeeded(turn, exact, estimated));
    }

    private async Task<TurnId> StartAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        return turn;
    }

    private async Task<TurnRow> TurnAsync(TurnId id)
    {
        await using JournalReader reader = Journal.OpenReader();
        return (await reader.FindTurnAsync(id, Ct))!;
    }
}
