using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Projections;

/// <summary>
/// The projection's checks of the decision card (the owner, 2026-12-10): an offer is made in its own open turn and keeps its bounds; it is
/// answered as the owner's next turn starts, by a reply pressed or in words of their own; neither event changes a row, and a session
/// without them reads as before.
/// </summary>
public sealed class OfferProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request 1"u8);
    private static readonly Sha256Digest Answer = Sha256Digest.Compute("response"u8);
    private static readonly ContextStats Stats = new(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240);

    [Fact]
    public async Task An_offer_is_made_before_its_turn_ends_and_answered_as_the_next_turn_starts_pressed_or_typed()
    {
        TurnId asked = await AnsweredAsync();
        await Session.AppendAsync(Offer(asked), new TurnEnded(asked, TurnOutcome.EndTurn));

        TurnId pressed = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(pressed, Prompt, 11, Surface, Session.Policy), new OfferAnswered(asked, pressed, 0));
        await Session.AppendAsync(Offer(pressed), new TurnEnded(pressed, TurnOutcome.EndTurn));

        TurnId typed = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(typed, Prompt, 20, Surface, Session.Policy), new OfferAnswered(pressed, typed));

        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task An_offer_after_its_turn_ended_out_of_its_bounds_or_of_an_unknown_turn_is_refused()
    {
        TurnId turn = await AnsweredAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new OfferMade(turn, "Install it now?", "Why.", ["Only one"]));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OfferMade(turn, "Install it now?", "Why.", ["Yes", "**No**"]));
        await RejectedAsync(ErrorCodes.EntityNotFound, Offer(TurnId.New(Journal.Ids)));
        await Session.AppendAsync(new TurnEnded(turn, TurnOutcome.EndTurn));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Offer(turn));
    }

    [Fact]
    public async Task An_answer_names_a_reply_that_can_exist_and_is_written_while_its_own_turn_is_open()
    {
        TurnId asked = await AnsweredAsync();
        await Session.AppendAsync(Offer(asked), new TurnEnded(asked, TurnOutcome.EndTurn));
        TurnId next = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(next, Prompt, 11, Surface, Session.Policy));

        await RejectedAsync(ErrorCodes.PayloadInvalid, new OfferAnswered(asked, next, 3));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new OfferAnswered(asked, next, -1));
        await RejectedAsync(ErrorCodes.PreconditionViolated, new OfferAnswered(asked, asked));
    }

    private static OfferMade Offer(TurnId turn) => new(turn, "Install it now?", "The update fixes the crash on start.", ["Install now", "Wait for 2.1"]);

    private async Task<TurnId> AnsweredAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats), new TurnModelRequested(turn, 1, Request));
        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn));
        return turn;
    }
}
